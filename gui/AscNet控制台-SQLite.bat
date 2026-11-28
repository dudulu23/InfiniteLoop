@echo off
chcp 65001 >nul
cd /d "%~dp0"

rem SQLite 版面板：只启动服务端（Sqlite 后端），不启 MongoDB、不启游戏/代理，
rem 因此不需要管理员权限。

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

start "" pythonw.exe "%~dp0ascnet_console_sqlite.py"
