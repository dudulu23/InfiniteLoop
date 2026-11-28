"""AscNet 控制台 · SQLite 版（PySide6）。

与 `ascnet_console.py` 同一套外观与操作习惯，但只做一件事：用 **Sqlite 后端**（不启动 MongoDB）
拉起服务端，方便在本机验证本地存储能不能跑通。

服务端配置写到 `.runtime/sqlite-panel/config.json`，通过环境变量 `ASCNET_CONFIG` 传给进程，
不会改动仓库里被跟踪的 `Resources/Configs/config.json`。
"""

from __future__ import annotations

import json
import os
import re
import shutil
import socket
import sqlite3
import subprocess
import sys
import threading
import time
from pathlib import Path

from PySide6.QtCore import Qt, QTimer
from PySide6.QtGui import QFont, QTextCursor
from PySide6.QtWidgets import (
    QApplication, QCheckBox, QFileDialog, QFrame, QHBoxLayout, QLabel, QLineEdit,
    QMainWindow, QMessageBox, QPlainTextEdit, QPushButton, QSizePolicy,
    QVBoxLayout, QWidget,
)

APP_TITLE = "AscNet 控制台 · SQLite 版"
CREATE_NO_WINDOW = 0x08000000
SKIP_IDS = (
    "2120001,3001699,3001700,3001701,3001702,3001703,3001704,3001705,"
    "3001706,3001707,3001708,3001709,3001710,3001711,3001712,3001713,"
    "3001714,3001715,3001728"
)

BASE = Path(__file__).resolve().parent.parent
SERVER_PROJECT = BASE / "AscNet" / "AscNet.csproj"
SERVER_BIN = BASE / "AscNet" / "bin" / "Debug" / "net8.0"
SERVER_DLL = SERVER_BIN / "AscNet.dll"
BASE_CONFIG = BASE / "Resources" / "Configs" / "config.json"

RUN_DIR = BASE / ".runtime" / "sqlite-panel"
RUN_CONFIG = RUN_DIR / "config.json"
DEFAULT_DB = RUN_DIR / "asc_net.db"
SERVER_LOG = RUN_DIR / "server.out.log"
SERVER_ERR = RUN_DIR / "server.err.log"
SERVER_PID = RUN_DIR / "server.pid"
SETTINGS = RUN_DIR / "settings.json"
LOG_ARCHIVE_DIR = BASE / ".runtime" / "log-archive"

SDK_PORT = 8080
PROXY_PORT = 8081
PROXY_LOG = BASE / ".runtime" / "proxy-flows.log"
PROXY_SCRIPT = BASE / "proxy.py"
SERVER_IP_FILE = BASE / "server-ip.txt"
CLIENT_TXT = BASE / "client-bridge" / "client.txt"
CERT_PEM = BASE / "client-bridge" / "mitmproxy-ca-cert.pem"
DEFAULT_GAME_EXE = r"C:\Program Files\Punishing Gray Raven\Punishing Gray Raven Game\PGR.exe"
IPV4_RE = re.compile(r"^\d{1,3}(\.\d{1,3}){3}$")

# 打包 Android APK：AscNet.Android 项目 + 固定签名 keystore，产物固定为 dist/AscNet.apk。
APK_SCRIPT = BASE / "Scripts" / "build-apk.ps1"
APK_OUTPUT = BASE / "dist" / "AscNet.apk"


# ---------------------------------------------------------------- helpers
def port_open(port: int, host: str = "127.0.0.1", timeout: float = 0.4) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.settimeout(timeout)
        return sock.connect_ex((host, port)) == 0


def read_base_config() -> dict:
    """仓库里的服务端配置，作为 GameServer.Host/Port 等字段的来源。"""
    try:
        with open(BASE_CONFIG, encoding="utf-8-sig") as handle:
            data = json.load(handle)
        return data if isinstance(data, dict) else {}
    except (OSError, ValueError):
        return {}


def write_run_config(db_path: Path) -> dict:
    """生成只给本面板用的配置：其余字段沿用仓库配置，数据库换成 Sqlite。"""
    config = read_base_config()
    # 客户端拿到的 LoginGate.Ip 来自这里，必须与游戏侧代理使用的地址一致。
    server = config.get("GameServer")
    if not isinstance(server, dict):
        server = {}
    server["Host"] = read_server_ip()
    server.setdefault("Port", 2335)
    config["GameServer"] = server

    database = config.get("Database")
    if not isinstance(database, dict):
        database = {}
    database.update({
        "Provider": "Sqlite",
        "Path": str(db_path),
        "Name": database.get("Name") or "asc_net",
        "Host": database.get("Host") or "127.0.0.1",
        "Port": database.get("Port") or 27017,
    })
    config["Database"] = database
    config.setdefault("VerboseLevel", "Normal")

    RUN_DIR.mkdir(parents=True, exist_ok=True)
    with open(RUN_CONFIG, "w", encoding="utf-8") as handle:
        json.dump(config, handle, indent=2, ensure_ascii=False)
    return config


def game_port(config: dict) -> int:
    server = config.get("GameServer")
    port = server.get("Port") if isinstance(server, dict) else None
    return int(port) if isinstance(port, int) and 0 < port < 65536 else 2335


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
    """服务端对外提供的局域网 IP（server-ip.txt），与 start-game.ps1 使用同一份。"""
    return _read_first_line(SERVER_IP_FILE, IPV4_RE.match) or "127.0.0.1"


def read_game_exe() -> str:
    path = _read_first_line(CLIENT_TXT)
    return path.strip('"') if path else DEFAULT_GAME_EXE


def write_game_exe(exe: str) -> None:
    CLIENT_TXT.parent.mkdir(parents=True, exist_ok=True)
    try:
        lines = CLIENT_TXT.read_text(encoding="utf-8-sig").splitlines()
    except OSError:
        lines = []
    out, replaced = [], False
    for line in lines:
        text = line.strip().lstrip("\ufeff")
        if text and not text.startswith("#") and text.lower().endswith(".exe"):
            out.append(exe)
            replaced = True
        else:
            out.append(line)
    if not replaced:
        out.append(exe)
    CLIENT_TXT.write_text("\n".join(out) + "\n", encoding="utf-8")


def mitm_path() -> str | None:
    for candidate in (os.environ.get("MITMPROXY"), shutil.which("mitmdump"), shutil.which("mitmproxy")):
        if candidate:
            return candidate
    return None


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


def dotnet_path() -> str | None:
    return shutil.which("dotnet")


def load_settings() -> dict:
    try:
        with open(SETTINGS, encoding="utf-8-sig") as handle:
            data = json.load(handle)
        return data if isinstance(data, dict) else {}
    except (OSError, ValueError):
        return {}


def save_settings(**values) -> None:
    settings = load_settings()
    settings.update(values)
    try:
        RUN_DIR.mkdir(parents=True, exist_ok=True)
        with open(SETTINGS, "w", encoding="utf-8") as handle:
            json.dump(settings, handle, indent=2, ensure_ascii=False)
    except OSError:
        pass


def checkpoint_db(path: Path) -> str:
    """把 WAL 合并回主库文件：否则只拷 asc_net.db 会得到一个“空存档”（数据还在 -wal 里）。"""
    if not path.exists():
        return ""
    try:
        connection = sqlite3.connect(path)
        try:
            connection.execute("PRAGMA wal_checkpoint(TRUNCATE)")
            connection.commit()
        finally:
            connection.close()
        return ""
    except sqlite3.Error as exc:
        return str(exc)


def mongo_summary(config: dict) -> tuple[int, int]:
    """MongoDB 里的 (账户数, 玩家数)；pymongo 不可用或连不上时返回 (-1, -1)。

    只用来提醒“本地库不是那份存档”，不参与任何写入。
    """
    database = config.get("Database") or {}
    host = database.get("Host") or "127.0.0.1"
    port = int(database.get("Port") or 27017)
    name = database.get("Name") or "asc_net"

    if not port_open(port, host=host, timeout=0.3):
        return -1, -1
    try:
        from pymongo import MongoClient  # 可选依赖：没装就跳过检查
    except ImportError:
        return -1, -1

    try:
        db = MongoClient(host, port, serverSelectionTimeoutMS=1500)[name]
        accounts = db.accounts.count_documents({})
        players = db.players.count_documents({})
        return int(accounts), int(players)
    except Exception:  # noqa: BLE001 - 诊断用途，失败就是不检查
        return -1, -1


def db_player_count(path: Path) -> tuple[int, int]:
    """(玩家数, 账户数)：判断这个库到底是不是“有存档的库”。"""
    rows, error = db_stats(path)
    if error:
        return 0, 0
    players = sum(count for name, count in rows if name.endswith("/players"))
    accounts = sum(count for name, count in rows if name.endswith("/accounts"))
    return players, accounts


def clean_env() -> dict:
    env = os.environ.copy()
    for key in ("_PYI_APPLICATION_HOME_DIR", "_PYI_ARCHIVE_FILE",
                "_PYI_PARENT_PROCESS_LEVEL", "PYINSTALLER_RESET_ENVIRONMENT"):
        env.pop(key, None)
    # 本机只装了 .NET 6/9/10 运行时时，net8.0 产物也能跑。
    env["DOTNET_ROLL_FORWARD"] = "LatestMajor"
    env["ASCNET_SKIP_TASK_IDS"] = SKIP_IDS
    env["ASCNET_UNLIMITED_CALIBRATION"] = "1"
    return env


def archive_log(path: Path) -> Path | None:
    if not path.exists() or path.stat().st_size == 0:
        return None
    LOG_ARCHIVE_DIR.mkdir(parents=True, exist_ok=True)
    target = LOG_ARCHIVE_DIR / f"{path.stem}-{time.strftime('%Y%m%d-%H%M%S')}{path.suffix}"
    try:
        shutil.copy2(path, target)
        with open(path, "wb"):
            pass
        return target
    except OSError:
        return None


def format_size(num: int) -> str:
    for unit in ("B", "KB", "MB", "GB"):
        if num < 1024 or unit == "GB":
            return f"{num:.0f} {unit}" if unit == "B" else f"{num:.1f} {unit}"
        num /= 1024
    return f"{num:.1f} GB"


# ---------------------------------------------------------------- window
class MainWindow(QMainWindow):
    def __init__(self) -> None:
        super().__init__()
        self.server: subprocess.Popen | None = None
        self.proxy: subprocess.Popen | None = None
        self.proxy_log = None
        self.game: subprocess.Popen | None = None
        self.config: dict = {}
        # 记住上次选的数据库文件，否则每次打开都会退回默认库（正是“存档不对”的来源之一）。
        saved_db = load_settings().get("db_path")
        self.db_path: Path = Path(saved_db) if isinstance(saved_db, str) and saved_db else DEFAULT_DB
        self.log_offsets: dict[Path, int] = {SERVER_LOG: 0, SERVER_ERR: 0}
        # 打包 APK 在后台线程跑：输出先入队，由日志定时器搬到界面上（跨线程直接写控件不安全）。
        self._apk_proc: subprocess.Popen | None = None
        self._apk_lock = threading.Lock()
        self._apk_lines: list[str] = []
        self._apk_result: tuple[bool, str] | None = None

        self.setWindowTitle(APP_TITLE)
        self.resize(940, 700)
        self._build_ui()
        self._apply_style()

        RUN_DIR.mkdir(parents=True, exist_ok=True)
        self.append_log(f"[面板] 工作目录：{BASE}\n")
        self.append_log(f"[面板] 服务端配置：{RUN_CONFIG}\n")
        self.append_log(f"[面板] 数据库文件：{self.db_path}\n")
        self.append_log("[面板] 点「启动服务端」即可以 Sqlite 后端运行，不需要 MongoDB。\n\n")

        self.status_timer = QTimer(self)
        self.status_timer.timeout.connect(self._poll_status)
        self.status_timer.start(1000)

        self.log_timer = QTimer(self)
        self.log_timer.timeout.connect(self._poll_log)
        self.log_timer.start(500)

        self.db_timer = QTimer(self)
        self.db_timer.timeout.connect(self.refresh_db_stats)
        self.db_timer.start(3000)

    # ------------------------------------------------------------ layout
    def _build_ui(self) -> None:
        central = QWidget()
        outer = QVBoxLayout(central)
        outer.setContentsMargins(16, 14, 16, 14)
        outer.setSpacing(10)

        header = QHBoxLayout()
        title = QLabel(APP_TITLE)
        title.setFont(QFont("Microsoft YaHei UI", 14, QFont.Weight.Bold))
        header.addWidget(title)
        header.addStretch(1)
        self.lbl_server = QLabel("服务端：未运行")
        self.lbl_ports = QLabel("TCP -   HTTP -")
        for label in (self.lbl_server, self.lbl_ports):
            label.setFont(QFont("Microsoft YaHei UI", 9))
            header.addWidget(label)
            header.addSpacing(10)
        outer.addLayout(header)

        # 服务端卡片
        frame, body, _ = self._make_card("服务端（Sqlite 后端，不启动 MongoDB）")
        row = QHBoxLayout()
        row.setSpacing(8)

        # 开关即启停：拨到开=启动，拨到关=停止；状态每秒按真实端口校正。
        self.switch_server = QCheckBox("服务端")
        self.switch_server.setObjectName("switch")
        self.switch_server.setCursor(Qt.CursorShape.PointingHandCursor)
        self.switch_server.setToolTip("拨到开=启动服务端，拨到关=停止；关闭面板不会停止服务端")
        self.switch_server.toggled.connect(self.action_toggle_server)
        row.addWidget(self.switch_server)

        self.lbl_switch = QLabel("已停止")
        self.lbl_switch.setFont(QFont("Microsoft YaHei UI", 9))
        self.lbl_switch.setMinimumWidth(56)
        row.addWidget(self.lbl_switch)

        self._add_button(row, "重启", self.action_restart_server)
        self._add_button(row, "重新编译", self.action_build)
        self.btn_apk = self._add_button(row, "打包 APK", self.action_build_apk)
        row.addStretch(1)
        body.addLayout(row)

        self.lbl_server_detail = QLabel("")
        self.lbl_server_detail.setFont(QFont("Microsoft YaHei UI", 9))
        self.lbl_server_detail.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
        body.addWidget(self.lbl_server_detail)
        outer.addWidget(frame)

        # 游戏卡片
        frame, body, _ = self._make_card("游戏（客户端经 mitmproxy 转发到本服务端）")
        game_row = QHBoxLayout()
        game_row.setSpacing(8)
        self._add_button(game_row, "启动游戏", self.action_start_game, "primary")
        self._add_button(game_row, "停止游戏", self.action_stop_game)
        self._add_button(game_row, "游戏路径", self.action_browse_game_exe)
        game_row.addStretch(1)
        body.addLayout(game_row)

        self.lbl_game = QLabel("")
        self.lbl_game.setFont(QFont("Microsoft YaHei UI", 9))
        self.lbl_game.setWordWrap(True)
        self.lbl_game.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
        body.addWidget(self.lbl_game)
        outer.addWidget(frame)

        # 数据库卡片
        frame, body, _ = self._make_card("SQLite 数据库")
        path_row = QHBoxLayout()
        path_row.setSpacing(8)
        self.edit_db = QLineEdit(str(self.db_path))
        self.edit_db.setMinimumHeight(28)
        path_row.addWidget(self.edit_db, 1)
        self._add_button(path_row, "浏览", self.action_browse_db)
        self._add_button(path_row, "打开目录", self.action_open_db_dir)
        self._add_button(path_row, "新建空库", self.action_new_db)
        self._add_button(path_row, "刷新统计", self.refresh_db_stats)
        body.addLayout(path_row)

        import_row = QHBoxLayout()
        import_row.setSpacing(8)
        self._add_button(import_row, "从 MongoDB 导入存档", self.action_import_mongo)
        import_hint = QLabel("读取仓库配置里的 MongoDB（Host/Port/Name），覆盖当前 SQLite 库里同名集合")
        import_hint.setStyleSheet("color: #6b7280;")
        import_row.addWidget(import_hint, 1)
        body.addLayout(import_row)

        save_row = QHBoxLayout()
        save_row.setSpacing(8)
        self._add_button(save_row, "导出存档", self.action_export_save)
        self._add_button(save_row, "载入存档", self.action_import_save)
        save_hint = QLabel("导出=合并 WAL 后另存一份；载入=用选中的 .db 覆盖当前库（会先停服）")
        save_hint.setStyleSheet("color: #6b7280;")
        save_row.addWidget(save_hint, 1)
        body.addLayout(save_row)

        self.lbl_db_stats = QLabel("统计：-")
        self.lbl_db_stats.setFont(QFont("Microsoft YaHei UI", 9))
        self.lbl_db_stats.setWordWrap(True)
        self.lbl_db_stats.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
        body.addWidget(self.lbl_db_stats)
        outer.addWidget(frame)

        # 日志卡片
        frame, body, _ = self._make_card("服务端日志")
        log_row = QHBoxLayout()
        log_row.setSpacing(8)
        self._add_button(log_row, "清空显示", self.clear_log)
        self._add_button(log_row, "归档日志", self.action_archive_log)
        log_row.addStretch(1)
        body.addLayout(log_row)

        self.log_view = QPlainTextEdit()
        self.log_view.setReadOnly(True)
        self.log_view.setFont(QFont("Consolas", 9))
        self.log_view.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Expanding)
        body.addWidget(self.log_view, 1)
        outer.addWidget(frame, 1)

        self.setCentralWidget(central)

    def _make_card(self, title: str) -> tuple[QFrame, QVBoxLayout, QLabel]:
        frame = QFrame()
        frame.setObjectName("card")
        body = QVBoxLayout(frame)
        body.setContentsMargins(14, 12, 14, 12)
        body.setSpacing(8)
        label = QLabel(title)
        label.setFont(QFont("Microsoft YaHei UI", 10, QFont.Weight.Bold))
        body.addWidget(label)
        return frame, body, label

    def _add_button(self, row: QHBoxLayout, text: str, slot, kind: str = "") -> QPushButton:
        button = QPushButton(text)
        button.setMinimumHeight(30)
        button.setCursor(Qt.CursorShape.PointingHandCursor)
        if kind:
            button.setProperty("kind", kind)
        button.clicked.connect(slot)
        row.addWidget(button)
        return button

    def _apply_style(self) -> None:
        self.setStyleSheet(
            """
            QMainWindow, QWidget { background: #ffffff; color: #111827; }
            QFrame#card { background: #f7f8fa; border: 1px solid #e5e7eb; border-radius: 8px; }
            QLabel { color: #111827; }
            QLineEdit { background: #ffffff; border: 1px solid #d1d5db; border-radius: 6px; padding: 4px 8px; }
            QPushButton { background: #ffffff; border: 1px solid #d1d5db; border-radius: 6px; padding: 4px 12px; }
            QPushButton:hover { background: #f3f4f6; }
            QPushButton[kind="primary"] { background: #15803d; border-color: #15803d; color: #ffffff; font-weight: 600; }
            QPushButton[kind="primary"]:hover { background: #166534; }
            QPlainTextEdit { background: #ffffff; border: 1px solid #e5e7eb; border-radius: 6px; padding: 6px; }
            QCheckBox#switch { spacing: 8px; font-weight: 600; }
            QCheckBox#switch::indicator { width: 42px; height: 22px; border-radius: 11px;
                                          background: #d1d5db; border: 1px solid #cbd5e1; }
            QCheckBox#switch::indicator:checked { background: #15803d; border-color: #15803d; }
            """
        )

    # ------------------------------------------------------------ status
    def _poll_status(self) -> None:
        running = self.server is not None and self.server.poll() is None
        port = game_port(self.config) if self.config else 2335
        tcp = port_open(port)
        http = port_open(SDK_PORT)
        serving = running or (tcp and http)

        self.lbl_server.setText("服务端：运行中" if serving else "服务端：未运行")
        self.lbl_server.setStyleSheet(f"color: {'#15803d' if serving else '#6b7280'};")

        # 开关显示真实状态：本次启动或上一次面板留下、仍在监听的服务端都算“开”。
        self.switch_server.blockSignals(True)
        self.switch_server.setChecked(serving)
        self.switch_server.blockSignals(False)
        self.lbl_switch.setText("运行中" if serving else "已停止")
        self.lbl_switch.setStyleSheet(f"color: {'#15803d' if serving else '#6b7280'};")
        self.lbl_ports.setText(f"TCP {port} {'●' if tcp else '○'}   HTTP {SDK_PORT} {'●' if http else '○'}")
        self.lbl_ports.setStyleSheet("color: #374151;")

        if self.server is None:
            detail = ("由上一次面板或其它进程启动；本面板可直接拨开关停止。"
                      if serving else "未启动。启动后用手机/客户端连本机的 2335 与 8080。")
        elif running:
            detail = (f"PID {self.server.pid}｜配置 {RUN_CONFIG.name}｜"
                      f"数据库 {self.edit_db.text()}")
        else:
            detail = f"进程已退出（exit code {self.server.returncode}），详见下方日志。"
        self.lbl_server_detail.setText(detail)

        game_running = self.game is not None and self.game.poll() is None
        proxy_running = port_open(PROXY_PORT)
        self.lbl_game.setText(
            f"游戏：{read_game_exe()}\n"
            f"状态：{'运行中' if game_running else '未启动'}｜代理 {PROXY_PORT} {'●' if proxy_running else '○'}"
        )

    # ------------------------------------------------------------ server
    def _ensure_run_config(self) -> bool:
        try:
            self.db_path = Path(self.edit_db.text()).expanduser().resolve()
            self.config = write_run_config(self.db_path)
            self.db_path.parent.mkdir(parents=True, exist_ok=True)
            save_settings(db_path=str(self.db_path))
            return True
        except OSError as exc:
            QMessageBox.warning(self, APP_TITLE, f"写入配置失败：\n{exc}")
            return False

    def action_build(self) -> None:
        if not self._build(log_prefix="[编译] "):
            return

    # ------------------------------------------------------------ 打包 APK
    def action_build_apk(self) -> None:
        """把服务端打成 Android APK（Scripts/build-apk.ps1 → dist/AscNet.apk），输出进日志面板。"""
        if self._apk_proc is not None:
            return
        if not APK_SCRIPT.exists():
            QMessageBox.warning(self, APP_TITLE, f"找不到 {APK_SCRIPT}")
            return
        if dotnet_path() is None:
            QMessageBox.warning(
                self, APP_TITLE,
                "找不到 dotnet，打包 APK 需要 .NET SDK 与 android workload。\n"
                "安装命令见 Scripts\\build-apk.ps1 开头的提示。",
            )
            return
        answer = QMessageBox.question(
            self, APP_TITLE,
            f"产物：{APK_OUTPUT}\n\n"
            "会先清空 AscNet.Android 的 obj/bin，再执行 dotnet publish（Release）；"
            "有 signing.props 时用固定 keystore 签名，可覆盖安装并保留存档。\n\n"
            "首次打包可能需要下载 Android workload / SDK，耗时较长。开始打包吗？",
        )
        if answer != QMessageBox.StandardButton.Yes:
            return

        self.btn_apk.setEnabled(False)
        self.btn_apk.setText("打包中…")
        self.append_log(f"[APK] 开始打包 {APK_SCRIPT.name} → {APK_OUTPUT}\n")
        threading.Thread(target=self._apk_worker, daemon=True).start()

    def _apk_worker(self) -> None:
        # 用 -Command 包一层并设 OutputEncoding：-File 直接跑时 Write-Host 的中文按系统代码页输出，面板里会乱码。
        command = (
            "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; "
            f"& '{APK_SCRIPT}'"
        )
        try:
            proc = subprocess.Popen(
                ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", command],
                cwd=str(BASE), env=clean_env(),
                stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                text=True, encoding="utf-8", errors="replace",
                creationflags=CREATE_NO_WINDOW,
            )
        except OSError as exc:
            self._apk_result = (False, f"启动失败：{exc}")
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
                    with self._apk_lock:
                        self._apk_lines.append(text)
        finally:
            if proc.stdout:
                proc.stdout.close()
            code = proc.wait()
            self._apk_proc = None

        ok = code == 0 and APK_OUTPUT.exists()
        if ok:
            message = f"{APK_OUTPUT}（{format_size(APK_OUTPUT.stat().st_size)}）"
        else:
            message = next((line for line in reversed(tail) if line.strip()), f"退出码 {code}")
            if code == 0:
                message = f"脚本退出码 0，但没有生成 {APK_OUTPUT}"
        self._apk_result = (ok, message)

    def on_apk_done(self, ok: bool, message: str) -> None:
        self.btn_apk.setEnabled(True)
        self.btn_apk.setText("打包 APK")
        if ok:
            self.append_log(f"[APK] 打包完成：{message}\n")
            QMessageBox.information(
                self, APP_TITLE,
                f"APK 已生成：\n{message}\n\n换到手机上时用 adb install -r 覆盖安装即可保留存档。",
            )
        else:
            self.append_log(f"[APK] 打包失败：{message}\n")
            QMessageBox.critical(self, APP_TITLE, f"打包 APK 失败：\n{message}")

    def _build(self, log_prefix: str = "") -> bool:
        dotnet = dotnet_path()
        if dotnet is None:
            QMessageBox.warning(self, APP_TITLE, "找不到 dotnet，请先安装 .NET 8 SDK。")
            return False

        self.append_log(f"{log_prefix}dotnet build {SERVER_PROJECT.name} …\n")
        QApplication.setOverrideCursor(Qt.CursorShape.WaitCursor)
        try:
            result = subprocess.run(
                [dotnet, "build", str(SERVER_PROJECT), "-v:q", "--nologo"],
                cwd=str(BASE), env=clean_env(), capture_output=True, text=True,
                encoding="utf-8", errors="replace", creationflags=CREATE_NO_WINDOW,
            )
        finally:
            QApplication.restoreOverrideCursor()

        output = (result.stdout or "") + (result.stderr or "")
        self.append_log(output.strip() + "\n")
        if result.returncode != 0:
            QMessageBox.warning(self, APP_TITLE, "编译失败，详见日志。")
            return False

        self.append_log(f"{log_prefix}编译完成。\n")
        return True

    def action_start_server(self) -> None:
        if self.server is not None and self.server.poll() is None:
            self.append_log("[面板] 服务端已在运行。\n")
            return

        dotnet = dotnet_path()
        if dotnet is None:
            QMessageBox.warning(self, APP_TITLE, "找不到 dotnet，请先安装 .NET 8 SDK。")
            return

        if not SERVER_DLL.exists() and not self._build("[自动编译] "):
            return

        if not self._ensure_run_config():
            return

        # 本地库和 MongoDB 的存档不是一个：本地没有玩家，或者账户数比 Mongo 少
        # （典型现象：Mongo 里 123456 已经 80 级，本地库里 123456 是刚建的 1 级）。
        players, accounts = db_player_count(self.db_path)
        mongo_accounts, mongo_players = mongo_summary(self.config)
        if mongo_accounts >= 0:
            self.append_log(
                f"[存档] 本地：玩家 {players} / 账户 {accounts}；"
                f"MongoDB：玩家 {mongo_players} / 账户 {mongo_accounts}\n"
            )
        if mongo_accounts >= 0 and (players == 0 or mongo_accounts > accounts):
            answer = QMessageBox.question(
                self, APP_TITLE,
                "当前数据库看起来不是 MongoDB 里那份存档：\n"
                f"  本地：玩家 {players} / 账户 {accounts}\n"
                f"  MongoDB：玩家 {mongo_players} / 账户 {mongo_accounts}\n\n"
                f"数据库文件：{self.db_path}\n\n"
                "是否先从 MongoDB 导入存档再启动？\n（选「否」= 就用本地这份）",
            )
            if answer == QMessageBox.StandardButton.Yes:
                ok, _output = self._run_import(self.db_path)
                if not ok:
                    QMessageBox.warning(self, APP_TITLE, "导入失败，已取消启动（详见日志）。")
                    return
                self._checkpoint_current_db()

        # 端口被占多数是「另有一个服务端还在跑」（例如 MongoDB 版控制台），直接启动只会静默失败。
        busy = [str(port) for port in (game_port(self.config), SDK_PORT) if port_open(port)]
        if busy:
            answer = QMessageBox.question(
                self, APP_TITLE,
                f"端口 {' / '.join(busy)} 已被占用，可能已有服务端在运行。\n继续启动可能失败，是否继续？",
            )
            if answer != QMessageBox.StandardButton.Yes:
                return

        port = game_port(self.config)
        env = clean_env()
        env["ASCNET_CONFIG"] = str(RUN_CONFIG)

        RUN_DIR.mkdir(parents=True, exist_ok=True)
        if self.server is None or self.server.poll() is not None:
            archive_log(SERVER_LOG)
            archive_log(SERVER_ERR)
            self.log_offsets = {SERVER_LOG: 0, SERVER_ERR: 0}

        self.append_log(
            f"[服务端] 启动：Provider=Sqlite  db={self.db_path}\n"
            f"[服务端] 端口：TCP {port} / HTTP {SDK_PORT}\n"
        )

        out = open(SERVER_LOG, "ab", buffering=0)
        err = open(SERVER_ERR, "ab", buffering=0)
        self.server = subprocess.Popen(
            [dotnet, str(SERVER_DLL), "--urls", f"http://0.0.0.0:{SDK_PORT}"],
            cwd=str(SERVER_BIN), env=env, creationflags=CREATE_NO_WINDOW,
            stdout=out, stderr=err,
        )
        try:
            SERVER_PID.write_text(str(self.server.pid), encoding="ascii")
        except OSError:
            pass

    def action_toggle_server(self, checked: bool) -> None:
        """开关拨到开=启动，拨到关=停止（状态每秒按真实端口校正）。"""
        if checked:
            self.action_start_server()
        else:
            self.action_stop_server()

    def _remembered_pid(self) -> int | None:
        """上一次面板会话启动的服务端 PID（关掉面板后仍可停止它）。"""
        try:
            text = SERVER_PID.read_text(encoding="ascii").strip()
        except OSError:
            return None
        return int(text) if text.isdigit() else None

    def _kill_tree(self, pid: int) -> tuple[bool, str]:
        try:
            result = subprocess.run(
                ["taskkill", "/PID", str(pid), "/T", "/F"],
                capture_output=True, text=True, encoding="utf-8", errors="replace",
                creationflags=CREATE_NO_WINDOW, timeout=15,
            )
        except (OSError, subprocess.TimeoutExpired) as exc:
            return False, str(exc)
        text = ((result.stdout or "") + (result.stderr or "")).strip()
        return result.returncode == 0, text

    def _server_ports_open(self) -> bool:
        return port_open(game_port(self.config or read_base_config())) or port_open(SDK_PORT)

    def action_stop_server(self) -> None:
        pid = self.server.pid if self.server is not None else self._remembered_pid()
        if pid is None:
            self.append_log("[面板] 服务端未运行。\n")
            return

        _ok, detail = self._kill_tree(pid)
        if detail:
            self.append_log(f"[服务端] taskkill: {detail}\n")

        for _ in range(50):
            if not self._server_ports_open():
                break
            time.sleep(0.1)

        if self._server_ports_open():
            # 端口还在：进程没结束（常见于服务端由管理员身份启动、而面板没有权限）。
            self.append_log(f"[服务端] 停止失败，{game_port(self.config or read_base_config())}/{SDK_PORT} 仍在监听。\n")
            QMessageBox.warning(
                self, APP_TITLE,
                "无法结束服务端进程（拒绝访问）。\n\n"
                "该进程可能是以管理员身份启动的：请用「以管理员身份运行」打开本面板再关闭开关，"
                "或在任务管理器里结束对应的 dotnet 进程。",
            )
            self._poll_status()
            return

        try:
            SERVER_PID.unlink(missing_ok=True)
        except OSError:
            pass

        if self.server is not None:
            try:
                self.server.terminate()
            except OSError:
                pass
            self.server = None

        self.append_log(f"[服务端] 已停止（PID {pid}）。\n")

        # 服务端一停客户端必然断线，一起收掉，避免留下连不上服务器的游戏窗口。
        if self.game is not None and self.game.poll() is None:
            self.action_stop_game()
        self._stop_proxy()
        # 停服后立即合并 WAL：否则 asc_net.db 只有 4 KB，拷走就是一份“空存档”。
        self._checkpoint_current_db()

    def action_restart_server(self) -> None:
        self.action_stop_server()
        if self._server_ports_open():   # 没停掉就别再起一个，否则只会端口冲突
            return
        QTimer.singleShot(400, self.action_start_server)

    # ------------------------------------------------------------ game
    def action_browse_game_exe(self) -> None:
        current = Path(read_game_exe())
        chosen, _ = QFileDialog.getOpenFileName(
            self, "选择游戏可执行文件", str(current.parent if current.parent.exists() else BASE),
            "可执行文件 (*.exe)",
        )
        if not chosen:
            return
        try:
            write_game_exe(chosen)
        except OSError as exc:
            QMessageBox.warning(self, APP_TITLE, f"写入游戏路径失败：\n{exc}")
            return
        self.append_log(f"[游戏] 游戏路径已设为：{chosen}\n")

    def _proxy_env(self) -> dict:
        ip = read_server_ip()
        env = clean_env()
        sdk_url = f"http://{ip}:{SDK_PORT}"
        env["ASCNET_PROXY_TARGET"] = sdk_url
        env["ASCNET_PUBLIC_HTTP_ORIGIN"] = sdk_url
        env["ASCNET_PATCH_ORIGIN"] = sdk_url
        env["http_proxy"] = f"http://{ip}:{PROXY_PORT}"
        env["HTTP_PROXY"] = env["http_proxy"]
        env.pop("https_proxy", None)
        env.pop("HTTPS_PROXY", None)
        PROXY_LOG.parent.mkdir(parents=True, exist_ok=True)
        env["ASCNET_PROXY_LOG"] = str(PROXY_LOG)
        return env

    def _ensure_proxy(self) -> bool:
        if port_open(PROXY_PORT):
            return True

        mitm = mitm_path()
        if mitm is None:
            QMessageBox.warning(
                self, APP_TITLE,
                "找不到 mitmdump，无法转发客户端流量。\n请先执行：pip install mitmproxy",
            )
            return False
        if not PROXY_SCRIPT.exists():
            QMessageBox.warning(self, APP_TITLE, f"找不到 {PROXY_SCRIPT}")
            return False

        self.append_log(f"[代理] 启动 mitmproxy：0.0.0.0:{PROXY_PORT} → {read_server_ip()}:{SDK_PORT}\n")
        self.proxy_log = open(RUN_DIR / "proxy.log", "ab", buffering=0)
        self.proxy = subprocess.Popen(
            [mitm, "--listen-host", "0.0.0.0", "--listen-port", str(PROXY_PORT), "-s", "proxy.py"],
            cwd=str(BASE), env=self._proxy_env(), creationflags=CREATE_NO_WINDOW,
            stdout=self.proxy_log, stderr=self.proxy_log,
        )

        for _ in range(100):
            if port_open(PROXY_PORT):
                return True
            if self.proxy.poll() is not None:
                break
            time.sleep(0.1)

        self.append_log("[代理] 启动失败，详见 .runtime/sqlite-panel/proxy.log\n")
        return False

    def action_start_game(self) -> None:
        if not port_open(SDK_PORT) or not port_open(game_port(self.config or read_base_config())):
            QMessageBox.warning(
                self, APP_TITLE,
                "服务端还没运行（2335 / 8080 未监听）。\n请先点「启动服务端」，等状态变绿后再启动游戏。",
            )
            return

        exe = Path(read_game_exe())
        if not exe.exists():
            QMessageBox.warning(self, APP_TITLE, f"找不到游戏：\n{exe}\n\n请先点「游戏路径」设置。")
            return

        if not self._ensure_proxy():
            return

        ip = read_server_ip()
        env = self._proxy_env()
        for key in ("http_proxy", "HTTP_PROXY", "https_proxy", "HTTPS_PROXY"):
            env[key] = f"http://{ip}:{PROXY_PORT}"
        if CERT_PEM.exists():
            env["CURL_CA_BUNDLE"] = str(CERT_PEM)
            env["SSL_CERT_FILE"] = str(CERT_PEM)
        else:
            self.append_log(f"[游戏] 警告：缺少 {CERT_PEM}，HTTPS 请求可能无法解密。\n")

        self.append_log(f"[游戏] 启动 {exe}（代理 {ip}:{PROXY_PORT}）\n")
        self.game = subprocess.Popen([str(exe)], cwd=str(exe.parent), env=env)

    def action_stop_game(self) -> None:
        if self.game is not None and self.game.poll() is None:
            self.game.terminate()
            try:
                self.game.wait(timeout=5)
            except subprocess.TimeoutExpired:
                subprocess.run(["taskkill", "/PID", str(self.game.pid), "/T", "/F"],
                               capture_output=True, creationflags=CREATE_NO_WINDOW)
        # 游戏启动器可能另起进程，兜底按镜像名清一次。
        subprocess.run(["taskkill", "/IM", "PGR.exe", "/F"],
                       capture_output=True, creationflags=CREATE_NO_WINDOW)
        self.append_log("[游戏] 已停止。\n")

    def _stop_proxy(self) -> None:
        if self.proxy is not None and self.proxy.poll() is None:
            subprocess.run(["taskkill", "/PID", str(self.proxy.pid), "/T", "/F"],
                           capture_output=True, creationflags=CREATE_NO_WINDOW)
            self.append_log("[代理] 已停止。\n")

        handle = getattr(self, "proxy_log", None)
        if handle is not None:
            try:
                handle.close()
            except OSError:
                pass
            self.proxy_log = None

    # ------------------------------------------------------------ database
    def action_browse_db(self) -> None:
        chosen, _ = QFileDialog.getSaveFileName(
            self, "选择 SQLite 数据库文件", str(self.db_path), "SQLite (*.db *.sqlite);;所有文件 (*)"
        )
        if chosen:
            self.edit_db.setText(chosen)
            save_settings(db_path=str(Path(chosen).expanduser().resolve()))

    def action_open_db_dir(self) -> None:
        target = Path(self.edit_db.text()).expanduser().resolve().parent
        target.mkdir(parents=True, exist_ok=True)
        os.startfile(str(target))  # noqa: S606 - 桌面面板打开资源管理器

    def action_new_db(self) -> None:
        target = Path(self.edit_db.text()).expanduser().resolve()
        if target.exists():
            answer = QMessageBox.question(
                self, APP_TITLE,
                f"删除并重建空库？\n{target}\n\n这会清空该文件里的全部存档。",
            )
            if answer != QMessageBox.StandardButton.Yes:
                return
            for suffix in ("", "-wal", "-shm"):
                extra = Path(str(target) + suffix)
                if extra.exists():
                    try:
                        extra.unlink()
                    except OSError as exc:
                        QMessageBox.warning(self, APP_TITLE, f"无法删除 {extra.name}：\n{exc}")
                        return
        target.parent.mkdir(parents=True, exist_ok=True)
        try:
            sqlite3.connect(target).close()
        except sqlite3.Error as exc:
            QMessageBox.warning(self, APP_TITLE, f"创建失败：\n{exc}")
            return
        self.append_log(f"[数据库] 已新建空库：{target}\n")
        self.refresh_db_stats()

    def _run_import(self, target: Path) -> tuple[bool, str]:
        """执行 `AscNet --migrate-to-sqlite <target> --replace`，返回 (成功, 输出)。"""
        if not self._ensure_run_config():
            return False, "写入配置失败"

        dotnet = dotnet_path()
        if dotnet is None:
            return False, "找不到 dotnet，请先安装 .NET 8 SDK。"

        if not SERVER_DLL.exists() and not self._build("[自动编译] "):
            return False, "服务端未编译"

        env = clean_env()
        env["ASCNET_CONFIG"] = str(RUN_CONFIG)

        self.append_log(f"[导入] dotnet AscNet.dll --migrate-to-sqlite \"{target}\" --replace\n")
        QApplication.setOverrideCursor(Qt.CursorShape.WaitCursor)
        try:
            result = subprocess.run(
                [dotnet, str(SERVER_DLL), "--migrate-to-sqlite", str(target), "--replace"],
                cwd=str(SERVER_BIN), env=env, capture_output=True, text=True,
                encoding="utf-8", errors="replace", creationflags=CREATE_NO_WINDOW,
            )
        finally:
            QApplication.restoreOverrideCursor()

        output = ((result.stdout or "") + (result.stderr or "")).strip()
        self.append_log(output + "\n")
        self.refresh_db_stats()
        return result.returncode == 0, output

    def action_import_mongo(self) -> None:
        """把 MongoDB 存档复制进当前 SQLite 文件（`AscNet --migrate-to-sqlite`）。"""
        if self.server is not None and self.server.poll() is None:
            answer = QMessageBox.question(
                self, APP_TITLE,
                "导入前必须先停止服务端，否则内存里的旧数据会在下次写库时覆盖导入结果。\n现在停止并导入？",
            )
            if answer != QMessageBox.StandardButton.Yes:
                return
            self.action_stop_server()

        target = Path(self.edit_db.text()).expanduser().resolve()
        answer = QMessageBox.question(
            self, APP_TITLE,
            f"把 MongoDB 的存档复制到：\n{target}\n\n"
            "会清空该文件里同名的集合（账户/玩家/角色/背包/关卡/公会…），然后逐条写入。继续？",
        )
        if answer != QMessageBox.StandardButton.Yes:
            return

        ok, _output = self._run_import(target)
        if ok:
            self.append_log("[导入] 完成。\n")
            self._checkpoint_current_db()
        else:
            QMessageBox.warning(self, APP_TITLE, "导入失败，详见日志（MongoDB 需要处于运行状态）。")

    def action_export_save(self) -> None:
        """把当前库（合并 WAL 后）另存一份，便于备份或拷到手机。"""
        source = Path(self.edit_db.text()).expanduser().resolve()
        if not source.exists():
            QMessageBox.warning(self, APP_TITLE, f"找不到数据库文件：\n{source}")
            return

        error = checkpoint_db(source)
        if error:
            QMessageBox.warning(self, APP_TITLE, f"合并 WAL 失败：\n{error}")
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
            # 目标文件以前被当作数据库打开过时，旁边会残留 -wal/-shm；它们不是存档的一部分。
            for suffix in ("-wal", "-shm"):
                leftover = Path(str(target) + suffix)
                if leftover.exists():
                    leftover.unlink()
        except OSError as exc:
            QMessageBox.warning(self, APP_TITLE, f"导出失败：\n{exc}")
            return

        players, accounts = db_player_count(target)
        self.append_log(f"[存档] 已导出到 {target}（玩家 {players} / 账户 {accounts}）\n")
        QMessageBox.information(self, APP_TITLE, f"已导出：\n{target}\n\n玩家 {players} / 账户 {accounts}")

    def action_import_save(self) -> None:
        """用选中的 .db 覆盖当前库；必须先停服，否则内存数据会写回旧库。"""
        if self.server is not None and self.server.poll() is None:
            answer = QMessageBox.question(
                self, APP_TITLE,
                "载入存档前必须先停止服务端，否则内存里的旧数据会在下次写库时覆盖导入结果。\n现在停止并载入？",
            )
            if answer != QMessageBox.StandardButton.Yes:
                return
            self.action_stop_server()
            if self._server_ports_open():
                return

        source_name, _ = QFileDialog.getOpenFileName(
            self, "选择要载入的存档", str(Path(self.edit_db.text()).expanduser().resolve().parent),
            "SQLite 数据库 (*.db)",
        )
        if not source_name:
            return

        source = Path(source_name).expanduser().resolve()
        target = Path(self.edit_db.text()).expanduser().resolve()
        if source == target:
            QMessageBox.information(self, APP_TITLE, "选中的就是当前数据库，无需载入。")
            return

        players, accounts = db_player_count(source)
        answer = QMessageBox.question(
            self, APP_TITLE,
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
            QMessageBox.warning(self, APP_TITLE, f"载入失败：\n{exc}")
            return

        self.append_log(f"[存档] 已载入 {source} -> {target}\n")
        self.refresh_db_stats()

    def _checkpoint_current_db(self) -> None:
        """把 WAL 合并回 .db，保证这个文件单独拷走就是完整存档。"""
        target = Path(self.edit_db.text()).expanduser().resolve()
        error = checkpoint_db(target)
        if error:
            self.append_log(f"[数据库] checkpoint 失败：{error}\n")
        else:
            size = target.stat().st_size if target.exists() else 0
            self.append_log(f"[数据库] 已合并 WAL，{target.name} = {format_size(size)}\n")
        self.refresh_db_stats()

    def refresh_db_stats(self) -> None:
        target = Path(self.edit_db.text()).expanduser().resolve()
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
        # 存储里的键是 “库名/集合名”，界面上只显示集合名。
        detail = "；".join(f"{name.split('/', 1)[-1]} {count}" for name, count in rows[:8]) or "还没有文档"
        players = sum(count for name, count in rows if name.endswith("/players"))
        accounts = sum(count for name, count in rows if name.endswith("/accounts"))
        self.lbl_db_stats.setText(
            f"玩家 {players}｜账户 {accounts}｜共 {len(rows)} 个集合 / {total} 个文档（文件 {size}）\n{detail}"
        )

    # ------------------------------------------------------------ log
    def _poll_log(self) -> None:
        # 打包 APK 的线程只入队，由这里搬到界面上。
        with self._apk_lock:
            pending = self._apk_lines
            self._apk_lines = []
        if pending:
            self.append_log("\n".join(pending) + "\n")
        if self._apk_result is not None:
            ok_done, message = self._apk_result
            self._apk_result = None
            self.on_apk_done(ok_done, message)

        for path in (SERVER_LOG, SERVER_ERR):
            if not path.exists():
                continue
            offset = self.log_offsets.get(path, 0)
            try:
                size = path.stat().st_size
                if size < offset:          # 文件被归档/清空过
                    offset = 0
                with open(path, "rb") as handle:
                    handle.seek(offset)
                    data = handle.read()
                self.log_offsets[path] = offset + len(data)
            except OSError:
                continue
            if data:
                self.append_log(data.decode("utf-8", errors="replace"))

    def append_log(self, text: str) -> None:
        if not text:
            return
        self.log_view.moveCursor(QTextCursor.MoveOperation.End)
        self.log_view.insertPlainText(text)
        self.log_view.moveCursor(QTextCursor.MoveOperation.End)

    def clear_log(self) -> None:
        self.log_view.clear()

    def action_archive_log(self) -> None:
        archived = archive_log(SERVER_LOG)
        self.append_log(f"[面板] 已归档日志：{archived}\n" if archived else "[面板] 当前没有可归档的日志。\n")
        self.log_offset = 0

    # ------------------------------------------------------------ window events
    def closeEvent(self, event) -> None:  # noqa: N802
        # 与原面板一致：关面板只关界面，不询问、也不停止服务端/游戏/代理。
        # 服务端 PID 记在 .runtime/sqlite-panel/server.pid，下次打开面板仍可拨开关停掉它。
        # 打包 APK 例外：powershell → dotnet 整棵树都要结束，否则会留下还在写 obj/bin 的构建。
        build = self._apk_proc
        if build is not None and build.poll() is None:
            subprocess.run(
                ["taskkill", "/PID", str(build.pid), "/T", "/F"],
                capture_output=True, creationflags=CREATE_NO_WINDOW,
            )
        event.accept()


def main() -> int:
    app = QApplication(sys.argv)
    app.setFont(QFont("Microsoft YaHei UI", 9))
    window = MainWindow()
    window.show()
    return app.exec()


if __name__ == "__main__":
    raise SystemExit(main())
