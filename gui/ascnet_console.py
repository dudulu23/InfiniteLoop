"""AscNet 控制台（服务端 / 客户端自动判定，PySide6）。

服务端模式：AscNet + mitmproxy 状态、启停服务端与游戏、服务端日志。
客户端模式：本机代理、游戏进程、服务端连通性、证书、客户端游戏日志。
"""

from __future__ import annotations

import json
import locale
import os
import re
import shutil
import socket
import sqlite3
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
import zipfile
from pathlib import Path

from PySide6.QtCore import Qt, QObject, Signal
from PySide6.QtGui import QFont, QTextCursor
from PySide6.QtWidgets import (
    QApplication, QComboBox, QDialog, QFileDialog, QFrame, QHBoxLayout, QLabel,
    QLineEdit, QListWidget, QListWidgetItem, QMainWindow, QMessageBox, QPlainTextEdit,
    QPushButton, QSizePolicy, QVBoxLayout, QWidget,
)

APP_TITLE = "AscNet 控制台"
CREATE_NO_WINDOW = 0x08000000
REG_PATH = r"Software\Microsoft\Windows\CurrentVersion\Internet Settings"
IPV4_RE = re.compile(r"^\d{1,3}(\.\d{1,3}){3}$")
SKIP_IDS = (
    "2120001,3001699,3001700,3001701,3001702,3001703,3001704,3001705,"
    "3001706,3001707,3001708,3001709,3001710,3001711,3001712,3001713,"
    "3001714,3001715,3001728"
)
PAC_SUFFIXES = [
    ".kurogame.com", ".kurogame.net", ".kurogame.xyz",
    ".kurogames.com", ".kurogames.net",
    ".pgr-game.com", ".zspms-game.com",
    ".aliyuncs.com", ".anticheatexpert.com",
]


PYINSTALLER_ENV_KEYS = (
    "_PYI_APPLICATION_HOME_DIR", "_PYI_ARCHIVE_FILE",
    "_PYI_PARENT_PROCESS_LEVEL", "PYINSTALLER_RESET_ENVIRONMENT",
)


def running_python() -> str | None:
    """返回能执行 .py 的 Python。

    打包成 exe 后 sys.executable 是控制台自己，拿它去跑 run_steam.py 只会让
    PyInstaller 的引导器再启动一次嵌入式解释器（报 Failed to import encodings module）。
    """
    if not getattr(sys, "frozen", False):
        return sys.executable
    for name in ("python.exe", "python3.exe"):
        found = shutil.which(name)
        # WindowsApps 里的是应用商店别名，跑起来只会弹商店，不算可用解释器。
        if found and "\\WindowsApps\\" not in found:
            return found
    return None


def detect_role() -> tuple[str, Path]:
    """判定当前目录是服务端还是客户端。"""
    start = (
        Path(sys.executable).resolve().parent
        if getattr(sys, "frozen", False)
        else Path(__file__).resolve().parent
    )
    has_server_txt = (start / "server.txt").exists()

    def is_server_root(path: Path) -> bool:
        return (path / "Resources").exists() and (path / "run_steam.py").exists()

    if is_server_root(start) and not has_server_txt:
        return "server", start
    if has_server_txt:
        return "client", start
    if is_server_root(start.parent):
        return "server", start.parent
    for parent in start.parents:
        if is_server_root(parent):
            return "server", parent
    return "client", start


ROLE, BASE = detect_role()
IS_SERVER = ROLE == "server"

# 服务端路径
SERVER_IP_FILE = BASE / "server-ip.txt"
CFG_FILE = BASE / "Resources" / "Configs" / "config.json"
CLIENT_BRIDGE_SRV = BASE / "client-bridge" / "server.txt"
SERVER_LOG = BASE / ".runtime" / "bridge.out.log"
SERVER_ERR = BASE / ".runtime" / "bridge.err.log"
PROXY_LOG = BASE / ".runtime" / "proxy-flows.log"
# 服务端日志是追加写入的，每次启动都续写；历史日志会在启动前打包到这里，避免文件无限变大。
LOG_ARCHIVE_DIR = BASE / ".runtime" / "log-archive"
LOG_ARCHIVE_KEEP = 40

# 客户端路径
CLIENT_SRV_TXT = SERVER_IP_FILE if IS_SERVER else (BASE / "server.txt")
CLIENT_TXT = BASE / "client.txt" if not IS_SERVER else (BASE / "client-bridge" / "client.txt")
CERT_CER = BASE / "mitmproxy-ca-cert.cer" if not IS_SERVER else (BASE / "client-bridge" / "mitmproxy-ca-cert.cer")
CERT_PEM = BASE / "mitmproxy-ca-cert.pem" if not IS_SERVER else (BASE / "client-bridge" / "mitmproxy-ca-cert.pem")
PAC_FILE = (BASE / ".runtime" / "pgr-proxy.pac") if IS_SERVER else (BASE / "pgr-proxy.pac")
PROXY_BACKUP = BASE / ".runtime" / "proxy-backup.json" if IS_SERVER else BASE / "proxy-backup.json"
GAME_LOG_DIR = (
    Path(os.environ.get("USERPROFILE", ""))
    / "AppData" / "LocalLow" / "kurogame" / "战双帕弥什" / "log"
)

# 本地资源镜像：开启后 config.tab 的 PrimaryCdns/SecondaryCdns 被改写成这台机器，
# 客户端从本机 8090 下载/续装资源；关闭（默认）时客户端仍走官方 CDN。
MIRROR_SCRIPT = BASE / "cdn_mirror.py"
MIRROR_STATE = BASE / ".runtime" / "cdn-mirror.json"
MIRROR_LOG = BASE / ".runtime" / "cdn-mirror.log"
MIRROR_PORT = 8090
DEFAULT_MIRROR_DIR = BASE / ".runtime" / "cdn-mirror"
# 与 cdn_mirror.py 的命令行示例一致：CN 的 PrimaryCdns/SecondaryCdns，镜像 miss 时回源官方。
MIRROR_UPSTREAMS = (
    "http://prod-zspns-txcdn.kurogame.com",
    "http://prod-zspnsalicdn.kurogame.com",
)
MIRROR_HEADER = "X-AscNet-Mirror"
# 批量补资源（不启动客户端）：按 CDN 索引把缺的文件抓进镜像目录。
FETCH_SCRIPT = BASE / "Scripts" / "fetch_cdn_tree.py"
FETCH_PLATFORMS = (("android", "Android"), ("standalone", "PC / Steam"))

# 打包 Android APK：AscNet.Android 项目 + 固定签名 keystore，产物固定为 dist/AscNet.apk。
APK_SCRIPT = BASE / "Scripts" / "build-apk.ps1"
APK_OUTPUT = BASE / "dist" / "AscNet.apk"


# ---------------------------------------------------------------- helpers
def archive_log(path: Path, clear: bool = True) -> Path | None:
    """把日志压缩进 .runtime/log-archive（文件名带时间戳），返回归档文件。

    clear=True 会清空原日志：只在服务端已停止时用，否则写入方仍持有旧偏移，会把文件写回原大小。
    """
    try:
        if path.stat().st_size <= 0:
            return None
    except OSError:
        return None
    try:
        LOG_ARCHIVE_DIR.mkdir(parents=True, exist_ok=True)
    except OSError:
        return None
    stamp = time.strftime("%Y%m%d-%H%M%S")
    target = LOG_ARCHIVE_DIR / f"{path.stem}-{stamp}.zip"
    suffix = 1
    while target.exists():
        target = LOG_ARCHIVE_DIR / f"{path.stem}-{stamp}-{suffix}.zip"
        suffix += 1
    try:
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as bundle:
            bundle.write(path, arcname=path.name)
    except (OSError, zipfile.BadZipFile, RuntimeError):
        return None
    if clear:
        try:
            with open(path, "wb") as handle:
                handle.write(f"[已归档为 {target.name} {time.strftime('%Y-%m-%d %H:%M:%S')}]\r\n".encode())
        except OSError:
            pass
    prune_archives()
    return target


def prune_archives(keep: int = LOG_ARCHIVE_KEEP) -> None:
    """归档目录只保留最近 keep 个包，避免归档本身无限增长。"""
    try:
        bundles = sorted(LOG_ARCHIVE_DIR.glob("*.zip"), key=lambda p: p.stat().st_mtime, reverse=True)
    except OSError:
        return
    for stale in bundles[keep:]:
        try:
            stale.unlink()
        except OSError:
            pass


def _read_first_line(path: Path, validator=None) -> str:
    try:
        for line in path.read_text(encoding="utf-8-sig").splitlines():
            text = line.strip().lstrip("\ufeff")
            if not text or text.startswith("#"):
                continue
            if validator is None or validator(text):
                return text
    except OSError:
        pass
    return ""


def read_server_ip() -> str:
    ip = _read_first_line(CLIENT_SRV_TXT if not IS_SERVER else SERVER_IP_FILE, IPV4_RE.match)
    return ip or "127.0.0.1"


def read_game_exe() -> str:
    path = _read_first_line(CLIENT_TXT)
    if path:
        return path.strip('"')
    return r"C:\Program Files\Punishing Gray Raven\Punishing Gray Raven Game\PGR.exe"


def _replace_or_append(path: Path, value: str, validator) -> None:
    try:
        lines = path.read_text(encoding="utf-8-sig").splitlines()
    except OSError:
        lines = []
    out, replaced = [], False
    for line in lines:
        text = line.strip().lstrip("\ufeff")
        if text and not text.startswith("#") and validator(text):
            out.append(value)
            replaced = True
        else:
            out.append(line)
    if not replaced:
        out.append(value)
    path.write_text("\n".join(out) + "\n", encoding="utf-8")


def write_server_ip(ip: str) -> None:
    if IS_SERVER:
        _replace_or_append(SERVER_IP_FILE, ip, IPV4_RE.match)
        if CLIENT_BRIDGE_SRV.parent.exists():
            _replace_or_append(CLIENT_BRIDGE_SRV, ip, IPV4_RE.match)
        if CFG_FILE.exists():
            cfg = json.loads(CFG_FILE.read_text(encoding="utf-8-sig"))
            cfg.setdefault("GameServer", {})
            cfg["GameServer"]["Host"] = ip
            cfg["GameServer"].setdefault("Port", 2335)
            CFG_FILE.write_text(json.dumps(cfg, ensure_ascii=False, indent=2), encoding="utf-8")
    else:
        _replace_or_append(CLIENT_SRV_TXT, ip, IPV4_RE.match)


def write_game_exe(exe: str) -> None:
    path = CLIENT_TXT
    path.parent.mkdir(parents=True, exist_ok=True)
    _replace_or_append(path, exe, lambda s: s.lower().endswith(".exe"))


def port_open(host: str, port: int, timeout: float = 0.5) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.settimeout(timeout)
        return sock.connect_ex((host, port)) == 0


def process_running(exe: str) -> list[int]:
    try:
        out = subprocess.run(
            ["tasklist", "/FI", f"IMAGENAME eq {exe}", "/NH", "/FO", "CSV"],
            capture_output=True, text=True, timeout=3, creationflags=CREATE_NO_WINDOW,
        ).stdout
    except (OSError, subprocess.SubprocessError):
        return []
    pids = []
    for line in out.splitlines():
        parts = [p.strip('"') for p in line.split(",")]
        if len(parts) >= 2 and parts[0].lower() == exe.lower():
            try:
                pids.append(int(parts[1]))
            except ValueError:
                pass
    return pids


KILL_BRIDGE_PS = (
    "Get-CimInstance Win32_Process -Filter \"Name='python.exe'\" | "
    "Where-Object { $_.CommandLine -like '*run_steam.py*' } | "
    "ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }"
)

# 提权停止用：结束游戏，再结束 AscNet / mitmdump / run_steam.py（代理由面板自己还原）。
STOP_SCRIPT = """\
taskkill /IM PGR.exe /F 2>$null
taskkill /IM AscNet.exe /F 2>$null
taskkill /IM mitmdump.exe /F 2>$null
""" + KILL_BRIDGE_PS


def _decode_console(data: bytes) -> str:
    """taskkill / powershell 走系统代码页（中文 Windows 是 cp936），不能一律按 UTF-8 解。"""
    for encoding in (locale.getpreferredencoding(False), "utf-8"):
        try:
            return data.decode(encoding)
        except (UnicodeDecodeError, LookupError):
            continue
    return data.decode("utf-8", errors="replace")


def kill_process_tree() -> list[str]:
    """尽力结束 AscNet / mitmdump / run_steam.py，返回失败说明（空列表=已停干净）。

    以管理员身份启动的进程普通权限结束不了（taskkill 报 Access is denied / 拒绝访问），
    以前这里把输出丢进 DEVNULL，界面上就是「点了没反应」；现在把原因带出来交给界面决定是否提权。
    """
    problems: list[str] = []
    for exe in ("AscNet.exe", "mitmdump.exe"):
        try:
            done = subprocess.run(
                ["taskkill", "/IM", exe, "/F"], capture_output=True,
                timeout=15, creationflags=CREATE_NO_WINDOW,
            )
        except (OSError, subprocess.SubprocessError) as exc:
            problems.append(f"{exe}: {exc}")
            continue
        text = _decode_console((done.stdout or b"") + (done.stderr or b"")).strip()
        if done.returncode == 0 or done.returncode == 128:
            continue  # 0=已结束，128=本来就没在跑
        denied = "denied" in text.lower() or "拒绝访问" in text or "拒絕存取" in text
        problems.append(f"{exe}: " + ("权限不足（进程以管理员身份运行）" if denied else text))
    try:
        subprocess.run(
            ["powershell.exe", "-NoProfile", "-Command", KILL_BRIDGE_PS],
            capture_output=True, timeout=30, creationflags=CREATE_NO_WINDOW,
        )
    except (OSError, subprocess.SubprocessError) as exc:
        problems.append(f"run_steam.py: {exc}")
    # taskkill 返回 0 之后进程也可能还没退完，等一小会儿再确认。
    deadline = time.time() + 5
    while time.time() < deadline and process_running("AscNet.exe"):
        time.sleep(0.3)
    if process_running("AscNet.exe") and not any("AscNet.exe" in item for item in problems):
        problems.append("AscNet.exe: 仍在运行（可能是权限不足）")
    return problems



def _reg_get(name: str):
    try:
        import winreg

        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, REG_PATH) as key:
            try:
                return winreg.QueryValueEx(key, name)[0]
            except OSError:
                return None
    except OSError:
        return None


def proxy_text() -> str:
    auto = _reg_get("AutoConfigURL")
    enabled = _reg_get("ProxyEnable")
    server = _reg_get("ProxyServer")
    if auto:
        return "PAC"
    if enabled == 1 and server:
        return "固定"
    return "直连"


def _reg_set(**values) -> None:
    import winreg

    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, REG_PATH, 0, winreg.KEY_SET_VALUE) as key:
        for name, value in values.items():
            if value is None:
                try:
                    winreg.DeleteValue(key, name)
                except OSError:
                    pass
            elif isinstance(value, int):
                winreg.SetValueEx(key, name, 0, winreg.REG_DWORD, value)
            else:
                winreg.SetValueEx(key, name, 0, winreg.REG_SZ, value)


def backup_proxy() -> None:
    if PROXY_BACKUP.exists():
        return
    PROXY_BACKUP.parent.mkdir(parents=True, exist_ok=True)
    PROXY_BACKUP.write_text(
        json.dumps({
            "ProxyEnable": int(_reg_get("ProxyEnable") or 0),
            "ProxyServer": _reg_get("ProxyServer") or "",
            "AutoConfigURL": _reg_get("AutoConfigURL") or "",
        }),
        encoding="utf-8",
    )


def set_pac_proxy(hostport: str) -> None:
    pac = (
        'var ASCNET_PROXY = "PROXY %s";\n'
        "function FindProxyForURL(url, host) {\n"
        "  var suffixes = %s;\n"
        "  for (var i = 0; i < suffixes.length; i++) {\n"
        "    if (host === suffixes[i].substring(1) || dnsDomainIs(host, suffixes[i])) return ASCNET_PROXY;\n"
        "  }\n"
        '  return "DIRECT";\n'
        "}\n"
    ) % (hostport, json.dumps(PAC_SUFFIXES))
    PAC_FILE.parent.mkdir(parents=True, exist_ok=True)
    PAC_FILE.write_text(pac, encoding="utf-8")
    _reg_set(AutoConfigURL="file:///" + str(PAC_FILE).replace("\\", "/"), ProxyEnable=0)


def restore_proxy() -> None:
    if not PROXY_BACKUP.exists():
        return
    try:
        # start-game.ps1 用 PowerShell 5.1 的 Set-Content -Encoding UTF8 写这个文件，带 BOM。
        data = json.loads(PROXY_BACKUP.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        # 备份损坏就别卡住“关闭代理”，按直连处理。
        data = {}
    _reg_set(
        AutoConfigURL=data.get("AutoConfigURL") or None,
        ProxyServer=data.get("ProxyServer") or None,
        ProxyEnable=int(data.get("ProxyEnable", 0)),
    )
    PROXY_BACKUP.unlink(missing_ok=True)


def _is_ascnet_pac(url: str) -> bool:
    return str(url or "").lower().rstrip("/").endswith("/" + PAC_FILE.name.lower())


def enable_proxy(hostport: str) -> None:
    """开启系统代理：先备份运行前的设置，再只把游戏域名指向 hostport。"""
    backup_proxy()
    set_pac_proxy(hostport)


def disable_proxy() -> None:
    """关闭系统代理。有备份就按备份还原；没有备份就走直连，并删掉本工具写的 PAC。"""
    if PROXY_BACKUP.exists():
        restore_proxy()
        # 备份里存着别的 AscNet PAC（例如客户端模式留下的）时，还原等于没关，直接判直连。
        if _is_ascnet_pac(_reg_get("AutoConfigURL")):
            _reg_set(AutoConfigURL=None)
    elif _is_ascnet_pac(_reg_get("AutoConfigURL")):
        # 只撤本工具写的 PAC；用户自建的 PAC 不动。
        _reg_set(AutoConfigURL=None)
    # 关就是关：还原出来的设置也不能再让代理处于启用状态。
    _reg_set(ProxyEnable=0)
    PAC_FILE.unlink(missing_ok=True)


def cert_installed() -> bool:
    try:
        out = subprocess.run(
            ["certutil", "-store", "-user", "Root", "mitmproxy"],
            capture_output=True, text=True, timeout=5, creationflags=CREATE_NO_WINDOW,
        ).stdout
        return "mitmproxy" in out.lower()
    except (OSError, subprocess.SubprocessError):
        return False


def latest_game_log() -> Path | None:
    try:
        files = sorted(GAME_LOG_DIR.glob("*.log"), key=lambda p: p.stat().st_mtime, reverse=True)
        return files[0] if files else None
    except OSError:
        return None


# ---------------------------------------------------------------- 版本切换
def _read_json(path: Path) -> dict:
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return {}
    return data if isinstance(data, dict) else {}


def _tool(name: str) -> str | None:
    found = shutil.which(name)
    # WindowsApps 里的是应用商店别名，跑起来只会弹商店，不算可用工具。
    return found if found and "\\WindowsApps\\" not in found else None


def _clean_env() -> dict:
    env = os.environ.copy()
    # 打包运行时 os.environ 里带着 PyInstaller 的临时目录变量，传给子进程会干扰启动。
    for key in PYINSTALLER_ENV_KEYS:
        env.pop(key, None)
    env["DOTNET_ROLL_FORWARD"] = "LatestMajor"
    env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    env["DOTNET_NOLOGO"] = "1"
    return env


# ---------------------------------------------------------------- 本地资源镜像
def mirror_state() -> dict:
    """本地镜像设置：enabled=客户端是否走本地镜像，cache=本地资源目录。"""
    data = _read_json(MIRROR_STATE)
    directory = str(data.get("cache") or "").strip()
    return {"enabled": bool(data.get("enabled")), "cache": directory or str(DEFAULT_MIRROR_DIR)}


def save_mirror_state(enabled: bool, cache: str) -> None:
    MIRROR_STATE.parent.mkdir(parents=True, exist_ok=True)
    MIRROR_STATE.write_text(
        json.dumps({"enabled": bool(enabled), "cache": cache}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )


def mirror_url(ip: str) -> str:
    """客户端 config.tab 里的 CDN 基址（与官方 PrimaryCdns 同形）。"""
    return f"http://{ip}:{MIRROR_PORT}/prod"


_MIRROR_PROBE = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def mirror_running() -> bool:
    """8090 上跑的是不是 cdn_mirror.py：按响应头识别，避免把别的服务当成镜像。"""
    if not port_open("127.0.0.1", MIRROR_PORT, 0.4):
        return False
    try:
        with _MIRROR_PROBE.open(f"http://127.0.0.1:{MIRROR_PORT}/", timeout=1.0) as response:
            return response.headers.get(MIRROR_HEADER) is not None
    except urllib.error.HTTPError as exc:
        return exc.headers.get(MIRROR_HEADER) is not None
    except (urllib.error.URLError, OSError):
        return False


def _mirror_dir(value: str) -> Path:
    return Path(value).expanduser().resolve()


def format_size(num: int) -> str:
    size = float(max(0, num))
    for unit in ("B", "KB", "MB", "GB", "TB"):
        if size < 1024 or unit == "TB":
            return f"{size:.0f} {unit}" if unit == "B" else f"{size:.1f} {unit}"
        size /= 1024
    return f"{size:.1f} TB"


DB_DEFAULT = "../save/asc_net.db"


def server_db_path() -> Path:
    """服务端 config.json 的 Database.Path；相对路径按 Resources 目录解析。"""
    database = _read_json(CFG_FILE).get("Database")
    value = database.get("Path") if isinstance(database, dict) else None
    path = Path(str(value)) if value else Path(DB_DEFAULT)
    return path if path.is_absolute() else (CFG_FILE.parent.parent / path).resolve()


def write_server_db_path(path: Path) -> None:
    """把 Database.Path 写回服务端 config.json（能落到 Resources 下就写相对路径）。"""
    data = _read_json(CFG_FILE)
    database = data.get("Database")
    if not isinstance(database, dict):
        database = {}
    database.setdefault("Name", "asc_net")
    # 默认 ../save/asc_net.db，配置文件保持可提交。
    try:
        database["Path"] = os.path.relpath(path, CFG_FILE.parent.parent).replace("\\", "/")
    except ValueError:
        database["Path"] = str(path)
    data["Database"] = database
    CFG_FILE.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")


def db_stats(path: Path) -> tuple[list[tuple[str, int]], str]:
    """只读打开数据库，返回每个集合的文档数；失败时返回原因。"""
    if not path.exists():
        return [], "数据库文件还不存在（首次启动后会创建）"
    try:
        connection = sqlite3.connect(f"file:{path.as_posix()}?mode=ro", uri=True, timeout=1.0)
        try:
            rows = connection.execute(
                "SELECT collection, COUNT(*) FROM documents GROUP BY collection ORDER BY collection"
            ).fetchall()
        finally:
            connection.close()
        return [(str(name), int(count)) for name, count in rows], ""
    except sqlite3.Error as exc:
        return [], str(exc)


def checkpoint_db(path: Path, timeout: float = 5.0) -> str:
    """把 WAL 合并回主库文件：否则只拷 asc_net.db 会得到一个“空存档”（数据还在 -wal 里）。"""
    if not path.exists():
        return ""
    try:
        wal = Path(str(path) + "-wal")
        # 没有待合并的 WAL 就别开写连接，省得在服务端运行时白等锁。
        if not wal.exists() or wal.stat().st_size == 0:
            return ""
    except OSError as exc:
        return str(exc)
    try:
        connection = sqlite3.connect(path, timeout=timeout)
        try:
            row = connection.execute("PRAGMA wal_checkpoint(TRUNCATE)").fetchone()
            connection.commit()
            # busy 时 SQLite 不报错，只是没合并；导出存档不能把半截数据拷走。
            if row and int(row[0]):
                return "数据库仍被占用（服务端正在写入）"
        finally:
            connection.close()
        return ""
    except sqlite3.Error as exc:
        return str(exc)


def merge_wal_quietly(path: Path) -> None:
    """面板后台顺手合并 WAL；服务端正在写库时拿不到锁就放弃，下次再试。"""
    if path.exists():
        checkpoint_db(path, timeout=0.5)


def db_player_count(path: Path) -> tuple[int, int]:
    rows, error = db_stats(path)
    if error:
        return 0, 0
    players = sum(count for name, count in rows if name.endswith("/players"))
    accounts = sum(count for name, count in rows if name.endswith("/accounts"))
    return players, accounts


def dir_stats(path: Path) -> tuple[int, float | None]:
    """目录树总字节数与最新文件修改时间（epoch 秒）；目录不存在返回 (0, None)。"""
    total = 0
    newest: float | None = None
    if not path.is_dir():
        return 0, None
    stack = [str(path)]
    while stack:
        current = stack.pop()
        try:
            with os.scandir(current) as entries:
                for entry in entries:
                    try:
                        if entry.is_dir(follow_symlinks=False):
                            stack.append(entry.path)
                        elif entry.is_file(follow_symlinks=False):
                            stat = entry.stat(follow_symlinks=False)
                            total += stat.st_size
                            if newest is None or stat.st_mtime > newest:
                                newest = stat.st_mtime
                    except OSError:
                        continue
        except OSError:
            continue
    return total, newest


_MIRROR_USAGE: dict[str, object] = {"key": None, "at": 0.0, "size": 0, "updated": None}


def mirror_usage(cache: str, refresh_after: float = 30.0) -> tuple[int, float | None]:
    """镜像目录的大小与最近更新时间。

    结果缓存 refresh_after 秒：轮询每 2 秒一次，全盘扫描不能跟着跑。
    """
    key = str(_mirror_dir(cache))
    now = time.time()
    if _MIRROR_USAGE.get("key") != key or now - float(_MIRROR_USAGE.get("at", 0.0)) >= refresh_after:
        size, updated = dir_stats(Path(key))
        _MIRROR_USAGE.update({"key": key, "at": now, "size": size, "updated": updated})
    return int(_MIRROR_USAGE["size"]), _MIRROR_USAGE["updated"]  # type: ignore[arg-type]


def guess_mirror_platform(cache: str) -> str:
    """按已有补丁内容猜默认平台：只看 index 不算（dry-run 也会写 index），有实际文件才算数。"""
    root = _mirror_dir(cache) / "prod" / "client" / "patch"
    best, best_score = "android", 0
    for platform in ("android", "standalone"):
        score = 0
        try:
            for tree_dir in root.glob(f"*/*/*/{platform}/Release/*/*"):
                try:
                    with os.scandir(tree_dir) as entries:
                        for entry in entries:
                            if entry.name != "index" and entry.is_file(follow_symlinks=False):
                                score += 1
                                if score >= 200:
                                    break
                except OSError:
                    continue
                if score >= 200:
                    break
        except OSError:
            continue
        if score > best_score:
            best, best_score = platform, score
    return best


def port_listener_pid(port: int) -> int | None:
    """端口当前 LISTENING 的进程 PID（netstat 解析），拿不到返回 None。"""
    try:
        out = subprocess.run(
            ["netstat", "-ano", "-p", "tcp"], capture_output=True, text=True,
            timeout=10, creationflags=CREATE_NO_WINDOW,
        ).stdout
    except (OSError, subprocess.SubprocessError):
        return None
    for line in (out or "").splitlines():
        cols = line.split()
        # 形如：TCP  0.0.0.0:8090  0.0.0.0:0  LISTENING  23540
        if len(cols) < 5 or cols[0].upper() != "TCP" or cols[3].upper() != "LISTENING":
            continue
        if cols[1].rsplit(":", 1)[-1] != str(port):
            continue
        try:
            return int(cols[4])
        except ValueError:
            return None
    return None


def _kill_pid(pid: int) -> bool:
    """taskkill 单个 PID；进程已经不在了（128）也算成功。"""
    try:
        done = subprocess.run(
            ["taskkill", "/PID", str(pid), "/F"], capture_output=True,
            timeout=15, creationflags=CREATE_NO_WINDOW,
        )
    except (OSError, subprocess.SubprocessError):
        return False
    return done.returncode in (0, 128)


def start_mirror(cache: str, log) -> tuple[bool, str]:
    """拉起 cdn_mirror.py：命中的路径本地出，miss 的路径回源官方 CDN 并缓存。"""
    if mirror_running():
        return True, f"本地镜像已在运行（{cache}）"
    if port_open("127.0.0.1", MIRROR_PORT, 0.4):
        return False, f"{MIRROR_PORT} 端口已被其它程序占用（不是 cdn_mirror.py），先关掉它再开本地镜像"
    python = running_python()
    if python is None:
        return False, "找不到 python.exe，无法启动本地镜像（需要 Python 3.10+ 并加入 PATH）"
    if not MIRROR_SCRIPT.exists():
        return False, f"找不到 {MIRROR_SCRIPT}"
    target = _mirror_dir(cache)
    try:
        target.mkdir(parents=True, exist_ok=True)
    except OSError as exc:
        return False, f"无法使用本地资源目录 {target}：{exc}"

    argv = [
        python, str(MIRROR_SCRIPT), "--cache", str(target),
        "--host", "0.0.0.0", "--port", str(MIRROR_PORT),
    ]
    for base in MIRROR_UPSTREAMS:
        argv += ["--upstream", base]
    MIRROR_LOG.parent.mkdir(parents=True, exist_ok=True)
    log(f"[镜像] 启动 cdn_mirror.py，本地资源目录 {target}\n")
    try:
        with open(MIRROR_LOG, "ab", buffering=0) as out:
            subprocess.Popen(
                argv, cwd=str(BASE), env=_clean_env(), creationflags=CREATE_NO_WINDOW,
                stdout=out, stderr=out,
            )
    except OSError as exc:
        return False, f"启动本地镜像失败：{exc}"

    deadline = time.time() + 10
    while time.time() < deadline and not mirror_running():
        time.sleep(0.3)
    if not mirror_running():
        return False, f"本地镜像 10 秒内未就绪，日志见 {MIRROR_LOG}"
    return True, f"本地镜像已启动：{mirror_url(read_server_ip())}（{target}）"


# 镜像可能以 python.exe / pythonw.exe / python3.exe 启动（面板外的启动方式不受控），
# 因此不限定进程名，只要求进程名以 python 开头且命令行带 cdn_mirror.py。
KILL_MIRROR_PS = (
    "Get-CimInstance Win32_Process | "
    "Where-Object { $_.Name -like 'python*' -and $_.CommandLine -like '*cdn_mirror.py*' } | "
    "ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }"
)


def stop_mirror() -> tuple[bool, str]:
    """停本地镜像。

    命令行能读到的实例先按命令行一起杀；读不到时（pythonw 启动、别的会话/提权启动，
    Win32_Process.CommandLine 为空）退回到结束 8090 的监听进程。判定成功要求端口
    真的空出来，避免出现「已请求结束但仍在监听」的假成功。
    """
    if not mirror_running():
        return True, "本地镜像本来就没在运行"

    problems: list[str] = []
    try:
        subprocess.run(
            ["powershell.exe", "-NoProfile", "-Command", KILL_MIRROR_PS],
            capture_output=True, timeout=30, creationflags=CREATE_NO_WINDOW,
        )
    except (OSError, subprocess.SubprocessError) as exc:
        problems.append(f"按命令行结束失败：{exc}")

    tried: set[int] = set()
    deadline = time.time() + 6
    while time.time() < deadline:
        listener = port_listener_pid(MIRROR_PORT)
        if listener is None and not mirror_running():
            return True, "本地镜像已停止"
        if listener is not None and listener not in tried:
            tried.add(listener)
            if not _kill_pid(listener):
                problems.append(f"PID {listener} 无法结束（可能需要管理员权限）")
        time.sleep(0.5)

    listener = port_listener_pid(MIRROR_PORT)
    where = f"PID {listener}" if listener else "占用者未知"
    detail = "；".join(problems)
    return False, (
        f"已请求结束镜像，但 {MIRROR_PORT} 仍在监听（{where}）"
        + (f"：{detail}" if detail else "")
        + "\n若该镜像以管理员身份启动，请用管理员身份运行控制台再关，或手动结束该 PID。"
    )


# ---------------------------------------------------------------- UI
class Bridge(QObject):
    status = Signal(dict)
    log = Signal(str)
    fetch_done = Signal(bool, str)
    apk_done = Signal(bool, str)


# ---------------------------------------------------------------- 服务器 mod
# 弹框直接读写 ServerMods/<id>/mod.json；服务端在启动时读取，纯数据可 /mod reload。
SERVER_MODS_DIR = BASE / "ServerMods"


def _mod_part_size(path: Path) -> tuple[int, int]:
    """返回 (表覆盖条数, 配置补丁数)；解析失败按 0 计。"""
    if not path.exists():
        return 0, 0
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return 0, 0
    if path.name == "configs.json":
        return 0, len(data) if isinstance(data, dict) else 0
    rows = 0
    if isinstance(data, dict):
        for section in ("update", "append"):
            part = data.get(section)
            if isinstance(part, dict):
                for value in part.values():
                    rows += len(value) if isinstance(value, (dict, list)) else 0
    return rows, 0


def read_server_mods() -> list[dict]:
    """读取 ServerMods/ 下的 mod（目录名即 id，_ 开头的目录忽略）。"""
    mods: list[dict] = []
    if not SERVER_MODS_DIR.is_dir():
        return mods
    for directory in sorted(SERVER_MODS_DIR.iterdir(), key=lambda item: item.name.lower()):
        if not directory.is_dir() or directory.name.startswith("_"):
            continue
        manifest = directory / "mod.json"
        if not manifest.exists():
            continue
        entry = {
            "id": directory.name, "path": directory, "name": directory.name,
            "description": "", "enabled": False, "features": [], "tables": 0, "configs": 0, "broken": False,
        }
        try:
            data = json.loads(manifest.read_text(encoding="utf-8-sig"))
        except (OSError, ValueError) as exc:
            entry.update(description=f"mod.json 读取失败：{exc}", broken=True)
            mods.append(entry)
            continue
        tables, _ = _mod_part_size(directory / "tables.json")
        _, configs = _mod_part_size(directory / "configs.json")
        entry.update(
            name=str(data.get("name") or directory.name),
            description=str(data.get("description") or ""),
            enabled=bool(data.get("enabled", True)),
            features=[str(value) for value in data.get("features") or []],
            tables=tables,
            configs=configs,
        )
        mods.append(entry)
    return mods


def set_server_mod_enabled(directory: Path, enabled: bool) -> None:
    """把 enabled 写回该 mod 的 mod.json，保留其它字段。"""
    manifest = directory / "mod.json"
    data = json.loads(manifest.read_text(encoding="utf-8-sig")) if manifest.exists() else {}
    data["enabled"] = bool(enabled)
    manifest.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


class ServerModsDialog(QDialog):
    """服务器 Mod 弹框：列出 ServerMods/，切换 enabled 并刷新。"""

    def __init__(self, parent: QWidget | None = None) -> None:
        super().__init__(parent)
        self.setWindowTitle("服务器 Mod")
        self.setMinimumSize(720, 460)
        self._mods: list[dict] = []

        layout = QVBoxLayout(self)
        layout.setContentsMargins(16, 14, 16, 14)
        layout.setSpacing(10)

        path = QLabel(f"目录：{SERVER_MODS_DIR}")
        path.setObjectName("hint")
        path.setWordWrap(True)
        layout.addWidget(path)

        self.list = QListWidget()
        self.list.currentRowChanged.connect(self._update_detail)
        layout.addWidget(self.list, 1)

        self.detail = QLabel("—")
        self.detail.setObjectName("hint")
        self.detail.setWordWrap(True)
        self.detail.setMinimumHeight(56)
        layout.addWidget(self.detail)

        buttons = QHBoxLayout()
        buttons.setSpacing(8)
        self.toggle_button = QPushButton("启用 / 停用")
        self.toggle_button.setFixedHeight(34)
        self.toggle_button.setCursor(Qt.PointingHandCursor)
        self.toggle_button.clicked.connect(self.toggle_current)
        buttons.addWidget(self.toggle_button)
        refresh = QPushButton("刷新")
        refresh.setFixedHeight(34)
        refresh.setCursor(Qt.PointingHandCursor)
        refresh.clicked.connect(self.reload)
        buttons.addWidget(refresh)
        buttons.addStretch(1)
        close = QPushButton("关闭")
        close.setFixedHeight(34)
        close.setCursor(Qt.PointingHandCursor)
        close.clicked.connect(self.close)
        buttons.addWidget(close)
        layout.addLayout(buttons)

        tip = QLabel("纯数据改动可用服务端 /mod reload；卡池与商店目录在服务端启动时构建，需重启服务端。")
        tip.setObjectName("hint")
        tip.setWordWrap(True)
        layout.addWidget(tip)

        self.reload()

    def reload(self) -> None:
        current = self.current_id()
        self._mods = read_server_mods()
        self.list.blockSignals(True)
        self.list.clear()
        for mod in self._mods:
            state = "开" if mod["enabled"] else "关"
            self.list.addItem(QListWidgetItem(f"[{state}] {mod['id']} — {mod['name']}"))
        self.list.blockSignals(False)
        if current:
            for row, mod in enumerate(self._mods):
                if mod["id"] == current:
                    self.list.setCurrentRow(row)
                    break
        if self.list.currentRow() < 0 and self._mods:
            self.list.setCurrentRow(0)
        self._update_detail()

    def current_id(self) -> str | None:
        mod = self.current_mod()
        return mod["id"] if mod else None

    def current_mod(self) -> dict | None:
        row = self.list.currentRow()
        return self._mods[row] if 0 <= row < len(self._mods) else None

    def _update_detail(self) -> None:
        mod = self.current_mod()
        if mod is None:
            self.detail.setText("没有 ServerMods/ 目录，或目录里没有可用的 mod。")
            self.toggle_button.setEnabled(False)
            return
        self.toggle_button.setEnabled(True)
        parts = [(mod["description"] or "").rstrip("。.") or "（无说明）"]
        if mod["features"]:
            parts.append("特性 " + "、".join(mod["features"]))
        if mod["tables"]:
            parts.append(f"表 {mod['tables']} 条")
        if mod["configs"]:
            parts.append(f"配置 {mod['configs']} 处")
        self.detail.setText("；".join(parts))

    def toggle_current(self) -> None:
        mod = self.current_mod()
        if mod is None:
            return
        enable = not mod["enabled"]
        try:
            set_server_mod_enabled(mod["path"], enable)
        except (OSError, ValueError) as exc:
            QMessageBox.warning(self, APP_TITLE, f"写入 {mod['id']}/mod.json 失败：{exc}")
            return
        self.reload()


class MainWindow(QMainWindow):
    def __init__(self) -> None:
        super().__init__()
        self.setWindowTitle(f"{APP_TITLE} - {'服务端' if IS_SERVER else '客户端'}")
        self.resize(1040, 800)
        self.setMinimumSize(880, 640)

        self.bridge = Bridge()
        self.bridge.status.connect(self.on_status)
        self.bridge.log.connect(self.append_log)
        self.bridge.fetch_done.connect(self.on_fetch_done)
        self.bridge.apk_done.connect(self.on_apk_done)

        self._alive = True
        self._log_offset = 0
        self._log_file: Path | None = None
        self._fetch_proc: subprocess.Popen | None = None
        self._apk_proc: subprocess.Popen | None = None
        # 上一次轮询看到的服务端状态，用来在停服后自动合并 WAL。
        self._server_was_up: bool | None = None
        # 「一键启动」先起服务端与代理，等端口就绪后再拉起游戏（以前由 start-game.ps1 负责）。
        self._pending_auto_game = False

        self._mods_dialog: ServerModsDialog | None = None
        self._build_ui()
        self._apply_style()
        self._apply_mirror_label()
        if IS_SERVER:
            self.refresh_db_stats()

        threading.Thread(target=self._poll_status, daemon=True).start()
        threading.Thread(target=self._poll_log, daemon=True).start()

    # ---------- 构建 ----------
    def _build_ui(self) -> None:
        root = QWidget()
        self.setCentralWidget(root)
        layout = QVBoxLayout(root)
        layout.setContentsMargins(18, 16, 18, 16)
        layout.setSpacing(12)

        cards = QHBoxLayout()
        cards.setSpacing(12)
        self.cards: dict[str, tuple[QFrame, QFrame, QLabel]] = {}
        titles = [
            ("primary", "服务端 8080/2335" if IS_SERVER else "服务端连通"),
            ("proxy", "系统代理"),
            ("game", "游戏进程"),
        ]
        if not IS_SERVER:
            titles.append(("aux", "mitmproxy 证书"))
        if IS_SERVER:
            titles.insert(1, ("mirror", "本地镜像 8090"))
        for key, title in titles:
            frame, bar, value = self._make_card(title)
            self.cards[key] = (frame, bar, value)
            cards.addWidget(frame)
        layout.addLayout(cards)

        buttons = QHBoxLayout()
        buttons.setSpacing(8)
        self.buttons: dict[str, QPushButton] = {}
        if IS_SERVER:
            self._add_button(buttons, "start_all", "一键启动", self.action_start_all, "primary")
            self._add_button(buttons, "stop_all", "一键停止", self.action_stop_all, "danger")
            self._add_button(buttons, "start_srv", "启动服务端", self.action_start_server)
            self._add_button(buttons, "stop_srv", "停止服务端", self.action_stop_server, "danger")
            self._add_button(buttons, "start_game", "启动游戏", self.action_start_game)
            self._add_button(buttons, "stop_game", "停止游戏", self.action_stop_game, "danger")
            self._add_button(buttons, "open_dir", "打开日志目录", self.action_open_dir)
        else:
            self._add_button(buttons, "start_client", "启动客户端", self.action_start_client, "primary")
            self._add_button(buttons, "stop_client", "停止客户端", self.action_stop_client, "danger")
            self._add_button(buttons, "test", "测试连接", self.action_test)
            self._add_button(buttons, "cert", "安装证书", self.action_install_cert)
            self._add_button(buttons, "open_dir", "打开游戏日志", self.action_open_dir)
        self._add_button(buttons, "clear", "清屏", self.clear_log)
        buttons.addStretch(1)
        layout.addLayout(buttons)

        # 开关类按钮单独一行，避免主行按钮过挤。
        switches = QHBoxLayout()
        switches.setSpacing(8)
        self._add_button(switches, "proxy_toggle", "关闭代理", self.action_toggle_proxy)
        if IS_SERVER:
            self._add_button(switches, "mirror_toggle", "开启本地镜像", self.action_toggle_mirror)
            self._add_button(switches, "archive_log", "归档日志", self.action_archive_log)
            self._add_button(switches, "build_apk", "打包 APK", self.action_build_apk)
            self._add_button(switches, "server_mods", "服务器 Mod", self.action_open_mods)
        switches.addStretch(1)
        layout.addLayout(switches)

        if IS_SERVER:
            mirror_row = QHBoxLayout()
            mirror_row.setSpacing(8)
            mirror_label = QLabel("本地镜像目录")
            mirror_label.setObjectName("hint")
            mirror_row.addWidget(mirror_label)
            self.mirror_edit = QLineEdit(mirror_state()["cache"])
            mirror_row.addWidget(self.mirror_edit, 1)
            mirror_row.addWidget(self._make_button("浏览", self.action_browse_mirror_dir))
            mirror_row.addWidget(self._make_button("保存目录", self.action_save_mirror_dir, "primary"))
            self.mirror_platform = QComboBox()
            for value, label in FETCH_PLATFORMS:
                self.mirror_platform.addItem(label, value)
            guessed = self.mirror_platform.findData(guess_mirror_platform(mirror_state()["cache"]))
            if guessed >= 0:
                self.mirror_platform.setCurrentIndex(guessed)
            mirror_row.addWidget(self.mirror_platform)
            self._add_button(mirror_row, "fetch_res", "更新资源", self.action_fetch_mirror)
            mirror_hint = QLabel("关=官方 CDN，开=本地镜像")
            mirror_hint.setObjectName("hint")
            mirror_row.addWidget(mirror_hint)
            layout.addLayout(mirror_row)

        ip_row = QHBoxLayout()
        ip_row.setSpacing(8)
        ip_label = QLabel("服务端 IP")
        ip_label.setObjectName("hint")
        ip_row.addWidget(ip_label)
        self.ip_edit = QLineEdit(read_server_ip())
        self.ip_edit.setFixedWidth(160)
        ip_row.addWidget(self.ip_edit)
        ip_row.addWidget(self._make_button("应用 IP", self.action_apply_ip, "primary"))
        if not IS_SERVER:
            ip_row.addWidget(self._make_button("自动检测", self.action_detect_ip))
        ip_hint = QLabel(
            "同步 server-ip.txt / client-bridge\\server.txt / config.json，重启服务端生效"
            if IS_SERVER else "写入 server.txt，重启客户端生效"
        )
        ip_hint.setObjectName("hint")
        ip_row.addWidget(ip_hint)
        ip_row.addStretch(1)
        layout.addLayout(ip_row)

        exe_row = QHBoxLayout()
        exe_row.setSpacing(8)
        exe_label = QLabel("游戏路径")
        exe_label.setObjectName("hint")
        exe_row.addWidget(exe_label)
        self.exe_edit = QLineEdit(read_game_exe())
        exe_row.addWidget(self.exe_edit, 1)
        exe_row.addWidget(self._make_button("浏览", self.action_browse_exe))
        exe_row.addWidget(self._make_button("保存路径", self.action_save_exe, "primary"))
        layout.addLayout(exe_row)

        if IS_SERVER:
            db_row = QHBoxLayout()
            db_row.setSpacing(8)
            db_label = QLabel("SQLite 存档")
            db_label.setObjectName("hint")
            db_row.addWidget(db_label)
            self.db_edit = QLineEdit(str(server_db_path()))
            db_row.addWidget(self.db_edit, 1)
            db_row.addWidget(self._make_button("浏览", self.action_browse_db))
            db_row.addWidget(self._make_button("打开目录", self.action_open_db_dir))
            db_row.addWidget(self._make_button("应用路径", self.action_apply_db_path, "primary"))
            layout.addLayout(db_row)

            db_ops = QHBoxLayout()
            db_ops.setSpacing(8)
            self._add_button(db_ops, "new_db", "新建空库", self.action_new_db)
            self._add_button(db_ops, "export_save", "导出存档", self.action_export_save)
            self._add_button(db_ops, "import_save", "载入存档", self.action_import_save)
            self._add_button(db_ops, "refresh_db", "刷新统计", self.refresh_db_stats)
            self.lbl_db_stats = QLabel("统计：-")
            self.lbl_db_stats.setObjectName("hint")
            self.lbl_db_stats.setWordWrap(True)
            db_ops.addWidget(self.lbl_db_stats, 1)
            layout.addLayout(db_ops)

        self.log_view = QPlainTextEdit()
        self.log_view.setReadOnly(True)
        self.log_view.setMaximumBlockCount(5000)
        self.log_view.setFont(QFont("Consolas", 9))
        self.log_view.setSizePolicy(QSizePolicy.Expanding, QSizePolicy.Expanding)
        self.log_view.setPlaceholderText(
            "服务端日志：.runtime\\bridge.out.log"
            if IS_SERVER
            else "客户端游戏日志：%USERPROFILE%\\AppData\\LocalLow\\kurogame\\战双帕弥什\\log"
        )
        layout.addWidget(self.log_view, 1)

    def _add_button(self, row: QHBoxLayout, key: str, text: str, slot, kind: str = "") -> None:
        btn = self._make_button(text, slot, kind)
        self.buttons[key] = btn
        row.addWidget(btn)

    def _make_card(self, title: str) -> tuple[QFrame, QFrame, QLabel]:
        frame = QFrame()
        frame.setObjectName("card")
        frame.setFixedHeight(92)
        frame.setSizePolicy(QSizePolicy.Expanding, QSizePolicy.Fixed)

        outer = QHBoxLayout(frame)
        outer.setContentsMargins(0, 0, 0, 0)
        outer.setSpacing(0)

        bar = QFrame()
        bar.setFixedWidth(4)
        bar.setStyleSheet("background:#cbd2da;border-top-left-radius:10px;border-bottom-left-radius:10px;")
        outer.addWidget(bar)

        body = QVBoxLayout()
        body.setContentsMargins(14, 12, 14, 12)
        body.setSpacing(4)
        name = QLabel(title)
        name.setObjectName("cardTitle")
        value = QLabel("—")
        value.setObjectName("cardValue")
        value.setWordWrap(True)
        body.addWidget(name)
        body.addWidget(value)
        body.addStretch(1)
        outer.addLayout(body, 1)
        return frame, bar, value

    def _make_button(self, text: str, slot, kind: str = "") -> QPushButton:
        btn = QPushButton(text)
        btn.setFixedHeight(34)
        btn.setCursor(Qt.PointingHandCursor)
        if kind == "primary":
            btn.setStyleSheet(
                "QPushButton{background:#2c6448;border:1px solid #3f8f66;color:#eafff2;"
                "border-radius:8px;padding:0 14px;font-size:13px;}"
                "QPushButton:hover{background:#357a58;}"
                "QPushButton:pressed{background:#245039;}"
            )
        elif kind == "danger":
            btn.setStyleSheet(
                "QPushButton{background:#6a2f33;border:1px solid #8f3f45;color:#ffecec;"
                "border-radius:8px;padding:0 14px;font-size:13px;}"
                "QPushButton:hover{background:#7d383d;}"
                "QPushButton:pressed{background:#5a272b;}"
            )
        btn.clicked.connect(slot)
        return btn

    def _apply_style(self) -> None:
        self.setStyleSheet(
            """
            QMainWindow, QWidget { background:#ffffff; }
            QFrame#card { background:#f7f8fa; border:1px solid #e5e7eb; border-radius:10px; }
            QLabel#cardTitle { color:#6b7280; font-size:12px; }
            QLabel#cardValue { color:#111827; font-size:15px; font-weight:600; background:transparent; }
            QLabel#hint { color:#6b7280; background:transparent; }
            QPushButton {
                background:#f3f4f6; color:#1f2937; border:1px solid #d7dbe0;
                border-radius:8px; padding:0 14px; font-size:13px;
            }
            QPushButton:hover { background:#e9ebef; }
            QPushButton:pressed { background:#dde1e6; }
            QLineEdit {
                background:#ffffff; color:#111827; border:1px solid #d7dbe0;
                border-radius:6px; padding:5px 8px; font-size:13px;
            }
            QLineEdit:focus { border-color:#2f855a; }
            QPlainTextEdit {
                background:#ffffff; color:#1f2937; border:1px solid #e5e7eb;
                border-radius:8px; padding:6px;
            }
            QScrollBar:vertical { background:#f7f8fa; width:10px; }
            QScrollBar::handle:vertical { background:#cbd2da; border-radius:5px; min-height:24px; }
            QScrollBar::add-line, QScrollBar::sub-line { height:0; }
            """
        )

    # ---------- 状态 ----------
    def _poll_status(self) -> None:
        while self._alive:
            try:
                ip = read_server_ip()
                data = {
                    "ip": ip,
                    "proxy": proxy_text(),
                    "game_pids": process_running("PGR.exe"),
                }
                if IS_SERVER:
                    data["server_up"] = port_open(ip, 8080) and bool(process_running("AscNet.exe"))
                    # 「一键启动」要等 2335/8081 也起来再拉游戏，否则客户端会先连空端口。
                    data["ready"] = data["server_up"] and port_open(ip, 2335) and port_open(ip, 8081)
                    # 8090 探测和镜像目录统计都放在轮询线程里跑，别让它们卡住界面。
                    state = mirror_state()
                    mirror_up = mirror_running()
                    size, updated = mirror_usage(state["cache"], 15.0 if mirror_up else 60.0)
                    data["mirror"] = {
                        "up": mirror_up, "enabled": state["enabled"],
                        "size": size, "updated": updated,
                    }
                else:
                    data["server_up"] = port_open(ip, 8080) and port_open(ip, 8081)
                    data["port_8080"] = port_open(ip, 8080)
                    data["port_8081"] = port_open(ip, 8081)
                    data["cert"] = cert_installed()
                self.bridge.status.emit(data)
            except Exception:
                pass
            time.sleep(2.0)

    def on_status(self, data: dict) -> None:
        def paint(key: str, text: str, color: str) -> None:
            _, bar, value = self.cards[key]
            value.setText(text)
            value.setStyleSheet(f"color:{color};")
            bar.setStyleSheet(
                f"background:{color};border-top-left-radius:10px;border-bottom-left-radius:10px;"
            )

        if IS_SERVER:
            if data["server_up"]:
                paint("primary", f"运行中\n{data['ip']}", "#15803d")
            else:
                paint("primary", f"已停止\n{data['ip']}", "#dc2626")
            # 服务端一停就把 WAL 并回主库，用户不需要知道 WAL 存在。
            if self._server_was_up and not data["server_up"]:
                self._merge_wal_in_background()
            self._server_was_up = data["server_up"]
            mirror = data["mirror"]
            if mirror["up"]:
                head = "运行中"
            elif mirror["enabled"]:
                head = "已开启·未运行"
            else:
                head = "已停止"
            detail = (
                f"更新 {time.strftime('%m-%d %H:%M', time.localtime(mirror['updated']))}"
                f" · {format_size(mirror['size'])}"
                if mirror["updated"] else "尚无缓存文件"
            )
            paint(
                "mirror",
                f"{head}<br><span style='font-size:11px;color:#6b7280'>{detail}</span>",
                "#15803d" if mirror["up"] else "#dc2626",
            )
            if self._pending_auto_game and data["ready"]:
                self._pending_auto_game = False
                if process_running("PGR.exe"):
                    self.append_log("[游戏] 检测到游戏已在运行，跳过自动启动\n")
                else:
                    self.append_log("[游戏] 服务端与代理已就绪，启动游戏\n")
                    self.action_start_game()
        else:
            if data["server_up"]:
                paint("primary", f"正常\n{data['ip']}", "#15803d")
            else:
                missing = [p for p, ok in (("8080", data["port_8080"]), ("8081", data["port_8081"])) if not ok]
                paint("primary", "不可达\n缺 " + "/".join(missing) if missing else "不可达", "#dc2626")
            paint("aux", "已安装" if data["cert"] else "未安装",
                  "#15803d" if data["cert"] else "#dc2626")

        proxy = data["proxy"]
        paint("proxy", proxy, "#2563eb" if proxy != "直连" else "#b45309")
        self.buttons["proxy_toggle"].setText("关闭代理" if proxy != "直连" else "开启代理")
        if IS_SERVER:
            self._apply_mirror_label(data["mirror"]["up"])

        pids = data["game_pids"]
        if pids:
            paint("game", "运行中\nPID " + ",".join(map(str, pids)), "#15803d")
        else:
            paint("game", "未运行", "#6b7280")

        game_up = bool(pids)
        if IS_SERVER:
            self.buttons["start_game"].setVisible(not game_up)
            self.buttons["stop_game"].setVisible(game_up)
            self.buttons["start_srv"].setVisible(not data["server_up"])
            self.buttons["stop_srv"].setVisible(data["server_up"])
            all_up = data["server_up"] and game_up
            self.buttons["start_all"].setVisible(not all_up)
            self.buttons["stop_all"].setVisible(all_up)
        else:
            self.buttons["start_client"].setVisible(not game_up)
            self.buttons["stop_client"].setVisible(game_up)

    # ---------- 日志 ----------
    # ---------- 服务器 mod ----------
    def action_open_mods(self) -> None:
        """弹出服务器 mod 管理框（不占主界面）。"""
        if self._mods_dialog is None:
            self._mods_dialog = ServerModsDialog(self)
        else:
            self._mods_dialog.reload()
        self._mods_dialog.show()
        self._mods_dialog.raise_()
        self._mods_dialog.activateWindow()

    def _attach_log(self, path: Path) -> None:
        """接管一个日志文件：从当前末尾开始跟，不回放历史内容。"""
        self._log_file = path
        try:
            self._log_offset = path.stat().st_size
        except OSError:
            self._log_offset = 0

    def _poll_log(self) -> None:
        while self._alive:
            try:
                if IS_SERVER:
                    path = SERVER_LOG
                    if path != self._log_file:
                        self._attach_log(path)
                else:
                    path = latest_game_log()
                    if path and path != self._log_file:
                        self._attach_log(path)
                        self.bridge.log.emit(f"--- {path.name} ---\n")
                if path and path.exists():
                    size = path.stat().st_size
                    if size < self._log_offset:
                        self._log_offset = 0
                    if size > self._log_offset:
                        with open(path, "rb") as fh:
                            fh.seek(self._log_offset)
                            chunk = fh.read(256 * 1024)
                            self._log_offset = fh.tell()
                        self.bridge.log.emit(chunk.decode("utf-8", errors="replace"))
            except Exception:
                pass
            time.sleep(0.8 if IS_SERVER else 1.2)

    def append_log(self, text: str) -> None:
        if not text:
            return
        cursor = self.log_view.textCursor()
        cursor.movePosition(QTextCursor.End)
        self.log_view.setTextCursor(cursor)
        self.log_view.insertPlainText(text)
        self.log_view.moveCursor(QTextCursor.End)

    def clear_log(self) -> None:
        self.log_view.clear()
        # 清屏只清显示；偏移停在当前末尾，不然下一轮会把历史整个再放一遍。
        if self._log_file:
            self._attach_log(self._log_file)
        else:
            self._log_offset = 0

    # ---------- 动作 ----------
    def action_archive_log(self) -> None:
        busy = bool(process_running("AscNet.exe"))
        saved = [p for p in (archive_log(t, clear=not busy)
                             for t in (SERVER_LOG, SERVER_ERR, PROXY_LOG)) if p]
        if not saved:
            QMessageBox.information(self, "AscNet", "没有可归档的日志。")
            return
        detail = "\n".join(p.name for p in saved)
        note = "" if not busy else "\n\n服务端仍在运行：已归档但未清空当前日志，重启服务端后 bridge.out.log 才会真正变小。"
        QMessageBox.information(self, "AscNet", f"已归档到 {LOG_ARCHIVE_DIR}：\n{detail}{note}")

    def _popen(self, args: list[str], cwd: Path | None = None, env: dict | None = None) -> None:
        subprocess.Popen(
            args, cwd=str(cwd) if cwd else None, env=env,
            creationflags=CREATE_NO_WINDOW,
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        )

    def action_start_all(self) -> None:
        """一键启动：服务端整链 → 系统代理 → 游戏。"""
        if not (BASE / "run_steam.py").exists():
            QMessageBox.warning(
                self, "AscNet",
                f"找不到 {BASE / 'run_steam.py'}，代码目录不完整。",
            )
            return
        ip = read_server_ip()
        # 一键启动只拉起服务端与游戏，本地镜像要用面板上的开关单独开。
        self._start_server(start_mirror=False)
        try:
            enable_proxy(f"{ip}:8081")
        except Exception as exc:
            QMessageBox.critical(self, "AscNet", f"设置代理失败: {exc}")
            return
        self.append_log(f"[代理] 已开启，游戏域名走 {ip}:8081；服务端就绪后自动启动游戏\n")
        self._pending_auto_game = True

    def action_stop_all(self) -> None:
        """一键停止：游戏 → 服务端整链 → 还原系统代理（面板自己完成，不依赖 start-game.ps1）。"""
        self._pending_auto_game = False
        self._popen(["taskkill", "/IM", "PGR.exe", "/F"])
        self.action_stop_server()
        try:
            disable_proxy()
        except Exception as exc:
            self.append_log(f"[代理] 还原失败：{exc}\n")
            return
        self.append_log("[代理] 已还原系统代理\n")

    def action_start_server(self) -> None:
        self._start_server(start_mirror=True)

    def _start_server(self, start_mirror: bool) -> None:
        python = running_python()
        if python is None:
            QMessageBox.warning(
                self, "AscNet",
                "找不到 python.exe，无法启动服务端。\n请安装 Python 3.10+ 并加入 PATH。",
            )
            return
        root = BASE
        script = root / "run_steam.py"
        if not script.exists():
            QMessageBox.warning(self, "AscNet", f"找不到 {script}，代码目录不完整。")
            return
        ip = read_server_ip()
        # 开启本地镜像时把 ASCNET_CDN_MIRROR 带进 mitmproxy，config.tab 的 CDN 行才会改写；
        # 关闭时清掉，客户端保持官方 CDN。_clean_env 已处理 PyInstaller/DOTNET 变量。
        env = self._mirror_env(self._ensure_mirror(start=start_mirror))
        env["ASCNET_SKIP_TASK_IDS"] = SKIP_IDS
        # 成员目标校准无限重选：服务端默认按零售语义（一次性），由启动脚本显式打开。
        env["ASCNET_UNLIMITED_CALIBRATION"] = "1"
        # 必须把输出重定向到控制台正在跟随的日志文件，否则界面上什么都看不到。
        SERVER_LOG.parent.mkdir(parents=True, exist_ok=True)
        # 历史日志先打包进 .runtime/log-archive，新进程从清空后的文件开始写，bridge.out.log 就不会越滚越大。
        # 旧 AscNet 还在跑时不能清空：它持有写入偏移，会把文件写回原大小并留下空洞。
        still_running = bool(process_running("AscNet.exe"))
        archive_log(SERVER_LOG, clear=not still_running)
        archive_log(SERVER_ERR, clear=not still_running)
        archive_log(PROXY_LOG, clear=not still_running)
        with open(SERVER_LOG, "ab", buffering=0) as out, open(SERVER_ERR, "ab", buffering=0) as err:
            subprocess.Popen(
                [
                    # 日志统一落在本仓库 .runtime，和面板跟随的日志文件一致。
                    python, str(script),
                    "--sdk-url", f"http://{ip}:8080",
                    "--proxy-host", "0.0.0.0", "--proxy-port", "8081",
                    "--client-dir", r"C:\Program Files\Punishing Gray Raven",
                    "--krsdk-cache-dir", os.path.join(os.environ.get("APPDATA", ""), r"KR_G148\A1393"),
                    "--proxy-https", "--proxy-log", str(PROXY_LOG),
                    "--no-ensure-account",
                ],
                cwd=str(root), env=env, creationflags=CREATE_NO_WINDOW,
                stdout=out, stderr=err,
            )

    def action_stop_server(self) -> None:
        self._pending_auto_game = False
        problems = kill_process_tree()
        if not problems:
            self.append_log("[服务端] 已停止 AscNet / mitmdump / run_steam.py\n")
            return
        self.append_log("[服务端] 停止失败：" + "；".join(problems) + "\n")
        text = "停止服务端失败：\n" + "\n".join(problems)
        if not any("权限不足" in item for item in problems):
            QMessageBox.warning(self, "AscNet", text)
            return
        answer = QMessageBox.question(
            self, "需要管理员权限",
            text + "\n\n服务端是以管理员身份启动的，当前控制台没有权限结束它。\n"
                   "是否弹出 UAC 提示，以管理员权限执行停止？\n"
                   "（以后直接用「以管理员身份运行」打开控制台，就不会再遇到这个问题。）",
        )
        if answer != QMessageBox.StandardButton.Yes:
            return
        script = BASE / ".runtime" / "stop-ascnet.ps1"
        script.parent.mkdir(parents=True, exist_ok=True)
        script.write_text(STOP_SCRIPT, encoding="utf-8-sig")
        command = (
            "Start-Process -FilePath powershell.exe -ArgumentList "
            f"'-NoProfile','-ExecutionPolicy','Bypass','-File','{script}' -Verb RunAs"
        )
        self._popen(["powershell.exe", "-NoProfile", "-Command", command])

    def _game_env(self) -> dict:
        ip = read_server_ip()
        env = os.environ.copy()
        cert = str(CERT_PEM)
        for key in ("http_proxy", "HTTP_PROXY", "https_proxy", "HTTPS_PROXY"):
            env[key] = f"http://{ip}:8081"
        env["CURL_CA_BUNDLE"] = cert
        env["SSL_CERT_FILE"] = cert
        return env

    def action_start_game(self) -> None:
        exe = Path(read_game_exe())
        if not exe.exists():
            QMessageBox.warning(self, "AscNet", f"找不到 {exe}\n请先在「游戏路径」里设置")
            return
        self._popen([str(exe)], cwd=exe.parent, env=self._game_env())

    def action_stop_game(self) -> None:
        self._popen(["taskkill", "/IM", "PGR.exe", "/F"])

    def action_start_client(self) -> None:
        ip = read_server_ip()
        try:
            enable_proxy(f"{ip}:8081")
        except Exception as exc:
            QMessageBox.critical(self, "AscNet", f"设置代理失败: {exc}")
            return
        self.action_start_game()

    def action_stop_client(self) -> None:
        self._popen(["taskkill", "/IM", "PGR.exe", "/F"])
        try:
            disable_proxy()
        except Exception as exc:
            QMessageBox.warning(self, "AscNet", f"恢复代理失败: {exc}")

    def action_toggle_proxy(self) -> None:
        """手动开/关系统代理，不用先启停服务端或游戏。"""
        if proxy_text() == "直连":
            ip = read_server_ip()
            try:
                enable_proxy(f"{ip}:8081")
            except Exception as exc:
                QMessageBox.critical(self, "AscNet", f"开启代理失败: {exc}")
                return
            self.append_log(f"[代理] 已开启，游戏域名走 {ip}:8081\n")
        else:
            try:
                disable_proxy()
            except Exception as exc:
                QMessageBox.critical(self, "AscNet", f"关闭代理失败: {exc}")
                return
            self.append_log("[代理] 已关闭，系统代理恢复直连\n")

    # ---------- 本地资源镜像 ----------
    def _apply_mirror_label(self, running: bool | None = None) -> None:
        if not IS_SERVER:
            return
        if running is None:
            running = mirror_running()
        self.buttons["mirror_toggle"].setText(
            "关闭本地镜像" if running else "开启本地镜像"
        )

    def _ensure_mirror(self, start: bool = True) -> str | None:
        """是否让客户端走本地镜像：返回镜像 CDN 地址，关闭或启动失败返回 None（走官方）。"""
        state = mirror_state()
        if not state["enabled"]:
            return None
        if not mirror_running():
            if not start:
                # 一键启动不替用户拉起镜像，本次仍走官方 CDN。
                return None
            ok, message = start_mirror(state["cache"], lambda text: self.bridge.log.emit(text))
            self.append_log(f"[镜像] {message}\n")
            if not ok:
                QMessageBox.warning(self, "AscNet", message + "\n\n本次启动仍使用官方 CDN。")
                return None
        self._apply_mirror_label()
        return mirror_url(read_server_ip())

    def _mirror_env(self, mirror: str | None) -> dict:
        """服务端子进程环境：开启镜像时给 ASCNET_CDN_MIRROR，关闭时清掉，保证走官方 CDN。"""
        env = _clean_env()
        if mirror:
            env["ASCNET_CDN_MIRROR"] = mirror
        else:
            env.pop("ASCNET_CDN_MIRROR", None)
        return env

    def action_toggle_mirror(self) -> None:
        """开/关本地资源镜像：开启=客户端资源走本机 8090，关闭=走官方 CDN。"""
        state = mirror_state()
        if mirror_running():
            ok, message = stop_mirror()
            if not ok:
                QMessageBox.critical(self, "AscNet", message)
                return
            save_mirror_state(False, state["cache"])
            self.append_log(f"[镜像] {message}；客户端资源下载改回官方 CDN，重启服务端后生效\n")
        else:
            cache = self.mirror_edit.text().strip() or state["cache"]
            ok, message = start_mirror(cache, lambda text: self.bridge.log.emit(text))
            if not ok:
                QMessageBox.critical(self, "AscNet", message)
                return
            target = _mirror_dir(cache)
            save_mirror_state(True, str(target))
            self.mirror_edit.setText(str(target))
            self.append_log(
                f"[镜像] {message}\n"
                f"[镜像] 客户端将从 {mirror_url(read_server_ip())} 取资源；"
                "重启服务端后 config.tab 才会指向镜像\n"
            )
        self._apply_mirror_label()

    def action_browse_mirror_dir(self) -> None:
        start = self.mirror_edit.text().strip() or mirror_state()["cache"]
        path = QFileDialog.getExistingDirectory(self, "选择本地镜像资源目录", start)
        if path:
            self.mirror_edit.setText(path)

    def action_save_mirror_dir(self) -> None:
        """改本地资源目录：镜像在跑就就地重启，让它切到新目录。"""
        text = self.mirror_edit.text().strip()
        if not text:
            QMessageBox.warning(self, "AscNet", "请先填写本地镜像资源目录")
            return
        try:
            target = _mirror_dir(text)
            target.mkdir(parents=True, exist_ok=True)
        except OSError as exc:
            QMessageBox.critical(self, "AscNet", f"无法使用该目录：{exc}")
            return
        state = mirror_state()
        save_mirror_state(state["enabled"], str(target))
        self.mirror_edit.setText(str(target))
        if state["enabled"] and mirror_running():
            stop_mirror()
            ok, message = start_mirror(str(target), lambda text: self.bridge.log.emit(text))
            self.append_log(f"[镜像] {message}\n")
            if not ok:
                QMessageBox.critical(self, "AscNet", message)
        elif state["enabled"]:
            self.append_log(f"[镜像] 资源目录已改为 {target}，下次开启镜像或启动服务端时生效\n")
        else:
            self.append_log(f"[镜像] 资源目录已保存为 {target}（本地镜像未开启）\n")
        self._apply_mirror_label()

    def action_fetch_mirror(self) -> None:
        """把官方 CDN 上缺的资源批量补进镜像目录，不启动客户端。"""
        if self._fetch_proc is not None:
            return
        if not FETCH_SCRIPT.exists():
            QMessageBox.warning(self, "AscNet", f"找不到 {FETCH_SCRIPT}")
            return
        python = running_python()
        if python is None:
            QMessageBox.warning(self, "AscNet", "找不到 python.exe，无法批量抓取资源（需要 Python 3.10+）")
            return
        cache = _mirror_dir(self.mirror_edit.text().strip() or mirror_state()["cache"])
        platform = self.mirror_platform.currentData() or "android"
        label = self.mirror_platform.currentText()
        answer = QMessageBox.question(
            self, "更新本地资源",
            f"资源目录：{cache}\n平台：{label}\n\n"
            "按官方 CDN 索引下载缺失文件，已存在且大小一致的文件自动跳过，"
            "重复执行就是增量更新。首次全量可能几十 GiB，耗时较长。\n\n开始吗？",
        )
        if answer != QMessageBox.StandardButton.Yes:
            return
        try:
            cache.mkdir(parents=True, exist_ok=True)
        except OSError as exc:
            QMessageBox.critical(self, "AscNet", f"无法使用该目录：{exc}")
            return
        state = mirror_state()
        save_mirror_state(state["enabled"], str(cache))
        self.mirror_edit.setText(str(cache))
        self.buttons["fetch_res"].setEnabled(False)
        self.buttons["fetch_res"].setText("更新中…")
        self.append_log(f"[资源] 开始批量抓取（{label}）→ {cache}\n")
        threading.Thread(
            target=self._fetch_worker, args=(python, str(cache), platform), daemon=True,
        ).start()

    def _fetch_worker(self, python: str, cache: str, platform: str) -> None:
        argv = [
            python, str(FETCH_SCRIPT),
            "--base-url", MIRROR_UPSTREAMS[0],
            "--out", cache,
            "--platform", platform,
            "--workers", "8",
            "--with-config",
        ]
        try:
            proc = subprocess.Popen(
                argv, cwd=str(BASE), env=_clean_env(),
                stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                text=True, encoding="utf-8", errors="replace",
                creationflags=CREATE_NO_WINDOW,
            )
        except OSError as exc:
            self.bridge.fetch_done.emit(False, f"启动失败：{exc}")
            return
        self._fetch_proc = proc
        lines: list[str] = []
        code = -1
        try:
            assert proc.stdout is not None
            for line in proc.stdout:
                text = line.rstrip()
                if text:
                    lines.append(text)
                    self.bridge.log.emit(text + "\n")
            code = proc.wait()
        finally:
            if proc.stdout:
                proc.stdout.close()
            self._fetch_proc = None
        ok = code == 0
        tail = " | ".join(lines[-3:]) if lines else f"退出码 {code}"
        self.bridge.fetch_done.emit(ok, tail)

    def on_fetch_done(self, ok: bool, message: str) -> None:
        self.buttons["fetch_res"].setEnabled(True)
        self.buttons["fetch_res"].setText("更新资源")
        # 让下一轮轮询重新统计目录，卡片上的大小/更新时间立刻反映刚抓完的结果。
        _MIRROR_USAGE["at"] = 0.0
        if ok:
            self.append_log(f"[资源] 更新完成：{message}\n")
        else:
            self.append_log(f"[资源] 更新失败：{message}\n")
            QMessageBox.warning(self, "AscNet", f"批量抓取失败：\n{message}")

    # ---------- 打包 APK ----------
    def action_build_apk(self) -> None:
        """把服务端打成 Android APK（Scripts/build-apk.ps1 → dist/AscNet.apk）。"""
        if self._apk_proc is not None:
            return
        if not APK_SCRIPT.exists():
            QMessageBox.warning(self, "AscNet", f"找不到 {APK_SCRIPT}")
            return
        if _tool("dotnet") is None:
            QMessageBox.warning(
                self, "AscNet",
                "找不到 dotnet.exe，打包 APK 需要 .NET SDK 与 android workload。\n"
                "安装命令见 Scripts\\build-apk.ps1 开头的提示。",
            )
            return
        answer = QMessageBox.question(
            self, "打包 APK",
            f"代码目录：{BASE}\n产物：{APK_OUTPUT}\n\n"
            "会先清空 AscNet.Android 的 obj/bin，再执行 dotnet publish（Release）；"
            "有 signing.props 时用固定 keystore 签名，可覆盖安装并保留存档。\n\n"
            "首次打包可能需要下载 Android workload / SDK，耗时较长。开始打包吗？",
        )
        if answer != QMessageBox.StandardButton.Yes:
            return
        self.buttons["build_apk"].setEnabled(False)
        self.buttons["build_apk"].setText("打包中…")
        self.append_log(f"[APK] 开始打包 {APK_SCRIPT.name} → {APK_OUTPUT}\n")
        threading.Thread(target=self._apk_worker, daemon=True).start()

    def _apk_worker(self) -> None:
        # 用 -Command 包一层并设 OutputEncoding：-File 直接跑时 Write-Host 的中文按系统代码页输出，面板里会乱码。
        command = (
            "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; "
            f"& '{APK_SCRIPT}'"
        )
        argv = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", command]
        try:
            proc = subprocess.Popen(
                argv, cwd=str(BASE), env=_clean_env(),
                stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                text=True, encoding="utf-8", errors="replace",
                creationflags=CREATE_NO_WINDOW,
            )
        except OSError as exc:
            self.bridge.apk_done.emit(False, f"启动失败：{exc}")
            return
        self._apk_proc = proc
        code = -1
        tail: list[str] = []
        try:
            assert proc.stdout is not None
            for line in proc.stdout:
                text = line.rstrip()
                if text:
                    tail.append(text)
                    self.bridge.log.emit(text + "\n")
            code = proc.wait()
        finally:
            if proc.stdout:
                proc.stdout.close()
            self._apk_proc = None
        ok = code == 0 and APK_OUTPUT.exists()
        if ok:
            message = f"{APK_OUTPUT}（{format_size(APK_OUTPUT.stat().st_size)}）"
        else:
            last = next((line for line in reversed(tail) if line.strip()), "")
            message = last or f"退出码 {code}"
            if code == 0:
                message = f"脚本退出码 0，但没有生成 {APK_OUTPUT}"
        self.bridge.apk_done.emit(ok, message)

    def on_apk_done(self, ok: bool, message: str) -> None:
        self.buttons["build_apk"].setEnabled(True)
        self.buttons["build_apk"].setText("打包 APK")
        if ok:
            self.append_log(f"[APK] 打包完成：{message}\n")
            QMessageBox.information(
                self, "AscNet",
                f"APK 已生成：\n{message}\n\n换到手机上时用 adb install -r 覆盖安装即可保留存档。",
            )
        else:
            self.append_log(f"[APK] 打包失败：{message}\n")
            QMessageBox.critical(self, "AscNet", f"打包 APK 失败：\n{message}")

    def action_test(self) -> None:
        ip = read_server_ip()
        lines = [
            f"服务端 IP: {ip}",
            f"8080 (SDK):   {'可达' if port_open(ip, 8080) else '不可达'}",
            f"8081 (代理):  {'可达' if port_open(ip, 8081) else '不可达'}",
            f"证书:        {'已安装' if cert_installed() else '未安装'}",
            f"系统代理:    {proxy_text()}",
            f"游戏路径:    {read_game_exe()}",
        ]
        QMessageBox.information(self, "连通性测试", "\n".join(lines))

    def action_install_cert(self) -> None:
        if not CERT_CER.exists():
            QMessageBox.warning(self, "AscNet", f"找不到 {CERT_CER}")
            return
        rc = subprocess.run(
            ["certutil", "-addstore", "-user", "Root", str(CERT_CER)],
            capture_output=True, text=True, creationflags=CREATE_NO_WINDOW,
        )
        if rc.returncode == 0:
            QMessageBox.information(self, "AscNet", "证书已安装到当前用户「受信任的根证书颁发机构」。")
        else:
            QMessageBox.critical(self, "AscNet", f"安装失败:\n{rc.stdout}\n{rc.stderr}")

    def action_open_dir(self) -> None:
        target = (BASE / ".runtime") if IS_SERVER else GAME_LOG_DIR
        if target.exists():
            self._popen(["explorer.exe", str(target)])
        else:
            QMessageBox.information(self, "AscNet", f"目录还不存在:\n{target}")

    def action_apply_ip(self) -> None:
        ip = self.ip_edit.text().strip()
        parts = ip.split(".")
        if len(parts) != 4 or not all(p.isdigit() and 0 <= int(p) <= 255 for p in parts):
            QMessageBox.warning(self, "AscNet", "IP 格式不正确，例如 192.168.2.14")
            return
        try:
            write_server_ip(ip)
        except Exception as exc:
            QMessageBox.critical(self, "AscNet", f"写入失败: {exc}")
            return
        QMessageBox.information(
            self, "AscNet",
            f"已写入 {ip}\n\n" + ("重启服务端后生效。" if IS_SERVER else "重启客户端后生效。"),
        )

    def action_detect_ip(self) -> None:
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            sock.connect(("8.8.8.8", 80))
            ip = sock.getsockname()[0]
            if ip and not ip.startswith("127."):
                self.ip_edit.setText(ip)
                return
        except OSError:
            pass
        finally:
            sock.close()
        QMessageBox.warning(self, "AscNet", "没有检测到可用的局域网 IP")

    def action_browse_exe(self) -> None:
        path, _ = QFileDialog.getOpenFileName(self, "选择 PGR.exe", str(Path(read_game_exe()).parent), "Executable (*.exe)")
        if path:
            self.exe_edit.setText(path)

    def action_save_exe(self) -> None:
        path = self.exe_edit.text().strip()
        if not path.lower().endswith(".exe"):
            QMessageBox.warning(self, "AscNet", "请选择 PGR.exe 的完整路径")
            return
        try:
            write_game_exe(path)
        except Exception as exc:
            QMessageBox.critical(self, "AscNet", f"写入失败: {exc}")
            return
        QMessageBox.information(self, "AscNet", f"已保存游戏路径:\n{path}")

    # ---------- SQLite 存档 ----------
    def _db_target(self) -> Path:
        return Path(self.db_edit.text()).expanduser().resolve()

    def action_browse_db(self) -> None:
        chosen, _ = QFileDialog.getSaveFileName(
            self, "选择 SQLite 数据库文件", str(server_db_path()), "SQLite (*.db *.sqlite);;所有文件 (*)"
        )
        if chosen:
            self.db_edit.setText(str(Path(chosen).expanduser().resolve()))

    def action_open_db_dir(self) -> None:
        target = self._db_target().parent
        target.mkdir(parents=True, exist_ok=True)
        os.startfile(str(target))  # noqa: S606 - 桌面面板打开资源管理器

    def action_apply_db_path(self) -> None:
        target = self._db_target()
        try:
            write_server_db_path(target)
        except OSError as exc:
            QMessageBox.critical(self, "AscNet", f"写入 config.json 失败：{exc}")
            return
        self.db_edit.setText(str(server_db_path()))
        self.refresh_db_stats()
        QMessageBox.information(self, "AscNet", f"已写入 Database.Path：\n{target}\n\n重启服务端后生效。")

    def action_new_db(self) -> None:
        target = self._db_target()
        if target.exists():
            answer = QMessageBox.question(
                self, "AscNet",
                f"删除并重建空库？\n{target}\n\n这会清空该文件里的全部存档。",
            )
            if answer != QMessageBox.StandardButton.Yes:
                return
            if process_running("AscNet.exe"):
                QMessageBox.warning(self, "AscNet", "先停止服务端再重建空库。")
                return
            for suffix in ("", "-wal", "-shm"):
                extra = Path(str(target) + suffix)
                if extra.exists():
                    try:
                        extra.unlink()
                    except OSError as exc:
                        QMessageBox.warning(self, "AscNet", f"无法删除 {extra.name}：\n{exc}")
                        return
        target.parent.mkdir(parents=True, exist_ok=True)
        try:
            sqlite3.connect(target).close()
        except sqlite3.Error as exc:
            QMessageBox.warning(self, "AscNet", f"创建失败：\n{exc}")
            return
        self.append_log(f"[数据库] 已新建空库：{target}\n")
        self.refresh_db_stats()

    def action_export_save(self) -> None:
        """把当前库（合并 WAL 后）另存一份，便于备份或拷到手机。"""
        source = self._db_target()
        if not source.exists():
            QMessageBox.warning(self, "AscNet", f"找不到数据库文件：\n{source}")
            return
        error = checkpoint_db(source)
        if error:
            QMessageBox.warning(
                self, "AscNet",
                f"存档正被服务端写入，无法合并 WAL：\n{error}\n\n请先停止服务端，再导出存档。",
            )
            return

        default = source.with_name(f"{source.stem}-{time.strftime('%Y%m%d-%H%M%S')}{source.suffix}")
        chosen, _ = QFileDialog.getSaveFileName(self, "导出存档", str(default), "SQLite 数据库 (*.db)")
        if not chosen:
            return

        target = Path(chosen)
        try:
            if target.exists():
                target.unlink()
            shutil.copy2(source, target)
            for suffix in ("-wal", "-shm"):
                leftover = Path(str(target) + suffix)
                if leftover.exists():
                    leftover.unlink()
        except OSError as exc:
            QMessageBox.warning(self, "AscNet", f"导出失败：\n{exc}")
            return

        players, accounts = db_player_count(target)
        self.append_log(f"[存档] 已导出到 {target}（玩家 {players} / 账户 {accounts}）\n")
        QMessageBox.information(self, "AscNet", f"已导出：\n{target}\n\n玩家 {players} / 账户 {accounts}")

    def action_import_save(self) -> None:
        """用选中的 .db 覆盖当前库；必须先停服，否则内存数据会写回旧库。"""
        if process_running("AscNet.exe"):
            answer = QMessageBox.question(
                self, "AscNet",
                "载入存档前必须先停止服务端，否则内存里的旧数据会在下次写库时覆盖导入结果。\n现在停止并载入？",
            )
            if answer != QMessageBox.StandardButton.Yes:
                return
            self.action_stop_server()
            deadline = time.time() + 20
            while time.time() < deadline and process_running("AscNet.exe"):
                time.sleep(0.5)
            if process_running("AscNet.exe"):
                QMessageBox.warning(self, "AscNet", "服务端还没停下来，已取消载入。")
                return

        source_name, _ = QFileDialog.getOpenFileName(
            self, "选择要载入的存档", str(self._db_target().parent), "SQLite 数据库 (*.db)"
        )
        if not source_name:
            return

        source = Path(source_name).expanduser().resolve()
        target = self._db_target()
        if source == target:
            QMessageBox.information(self, "AscNet", "选中的就是当前数据库，无需载入。")
            return

        players, accounts = db_player_count(source)
        answer = QMessageBox.question(
            self, "AscNet",
            f"用这个文件覆盖当前数据库？\n\n来源：{source}\n（玩家 {players} / 账户 {accounts}）\n\n"
            f"目标：{target}\n\n当前库的内容会被删除。",
        )
        if answer != QMessageBox.StandardButton.Yes:
            return

        try:
            for suffix in ("", "-wal", "-shm"):
                leftover = Path(str(target) + suffix)
                if leftover.exists():
                    leftover.unlink()
            shutil.copy2(source, target)
        except OSError as exc:
            QMessageBox.warning(self, "AscNet", f"载入失败：\n{exc}")
            return

        self.append_log(f"[存档] 已载入 {source} -> {target}\n")
        self.refresh_db_stats()

    def _merge_wal_in_background(self) -> None:
        """停服/关面板后把 WAL 静默合并回 .db，让这个文件单独拷走就是完整存档。"""
        target = self._db_target()
        threading.Thread(target=merge_wal_quietly, args=(target,), daemon=True).start()

    def refresh_db_stats(self) -> None:
        if not IS_SERVER:
            return
        target = self._db_target()
        # 先顺手合并 WAL（拿不到锁就算了），统计与文件大小才对得上。
        merge_wal_quietly(target)
        rows, error = db_stats(target)
        exists = target.exists()
        size = format_size(target.stat().st_size) if exists else "-"

        if error:
            if "no such table" in error:
                self.lbl_db_stats.setText(f"统计：空库，服务端启动后自动建表（文件 {size}）")
            else:
                self.lbl_db_stats.setText(f"统计：{error}（文件 {size}）")
            return

        total = sum(count for _, count in rows)
        detail = "；".join(f"{name.split('/', 1)[-1]} {count}" for name, count in rows[:8]) or "还没有文档"
        players = sum(count for name, count in rows if name.endswith("/players"))
        accounts = sum(count for name, count in rows if name.endswith("/accounts"))
        self.lbl_db_stats.setText(
            f"玩家 {players}｜账户 {accounts}｜共 {len(rows)} 个集合 / {total} 个文档（文件 {size}） · {detail}"
        )

    def closeEvent(self, event) -> None:  # noqa: N802
        self._alive = False
        # 关面板前合并 WAL，保证磁盘上的 .db 单独存在就是完整存档。
        if IS_SERVER:
            merge_wal_quietly(self._db_target())
        # 关面板时把还在跑的批量抓取一起停掉，留下的 .fetchpart 下次运行会自动清理。
        proc = self._fetch_proc
        if proc is not None and proc.poll() is None:
            proc.terminate()
        # 打包用的是 powershell → dotnet 两级进程，整棵结束掉，别留下还在写 obj/bin 的构建。
        build = self._apk_proc
        if build is not None and build.poll() is None:
            subprocess.run(
                ["taskkill", "/PID", str(build.pid), "/T", "/F"],
                capture_output=True, creationflags=CREATE_NO_WINDOW,
            )
        # 面板开着本地镜像时一起收掉，免得关掉界面后 8090 上留个没人管的 python 进程。
        if IS_SERVER and mirror_state()["enabled"]:
            stop_mirror()
        super().closeEvent(event)


def is_admin() -> bool:
    """当前进程是否持有管理员令牌（非 Windows 视为满足）。"""
    if sys.platform != "win32":
        return True
    try:
        import ctypes

        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return True


def relaunch_as_admin() -> bool:
    """用 UAC 提权重新拉起本脚本；已派生新实例返回 True。"""
    try:
        import ctypes

        script = Path(__file__).resolve()
        # 从 python.exe 启动时优先用同目录的 pythonw.exe 提权重启，避免多留一个控制台窗口。
        executable = Path(sys.executable)
        if executable.name.lower() == "python.exe" and (executable.parent / "pythonw.exe").exists():
            executable = executable.parent / "pythonw.exe"
        result = ctypes.windll.shell32.ShellExecuteW(
            None, "runas", str(executable), f'"{script}"', str(script.parent), 1)
        return result > 32
    except Exception:
        return False


def main() -> int:
    # 面板默认以管理员权限运行：修改系统代理、启停服务端/游戏、结束游戏进程都需要管理员令牌。
    # 入口脚本（AscNet控制台.bat）已经提权过，这里再兜一层，保证直接运行脚本时也不会降权。
    if not is_admin():
        if relaunch_as_admin():
            return 0
        import ctypes

        ctypes.windll.user32.MessageBoxW(
            None, "AscNet 控制台需要管理员权限才能管理系统代理与游戏进程。\n请在 UAC 提示中选择“是”后重试。",
            APP_TITLE, 0x10)
        return 1
    app = QApplication(sys.argv)
    app.setStyle("Fusion")
    # 白底主题：系统若是深色模式也强制浅色，避免对话框/滚动条跟着变黑。
    try:
        app.styleHints().setColorScheme(Qt.ColorScheme.Light)
    except (AttributeError, TypeError):
        pass
    window = MainWindow()
    window.show()
    return app.exec()


if __name__ == "__main__":
    sys.exit(main())
