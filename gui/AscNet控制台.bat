@echo off
chcp 65001 >nul
cd /d "%~dp0"

rem 面板默认以管理员权限打开：设置系统代理、启停服务端/游戏、结束游戏进程都需要管理员令牌。
rem 未提权时通过 UAC 重新启动本脚本，提权后的实例再继续往下执行。
fltmc >nul 2>nul
if errorlevel 1 (
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

where pythonw.exe >nul 2>nul
if errorlevel 1 (
    echo.
    echo  [!] 没有找到 Python，请先安装 Python 3.10+ 后执行:
    echo          pip install PySide6
    echo.
    pause
    exit /b 1
)

python -c "import PySide6" >nul 2>nul
if errorlevel 1 (
    echo.
    echo  [!] 缺少 PySide6，正在尝试安装...
    python -m pip install PySide6
    if errorlevel 1 (
        echo.
        echo  [!] 安装失败，请手动执行: pip install PySide6
        pause
        exit /b 1
    )
)

start "" pythonw.exe "%~dp0ascnet_console.py"
