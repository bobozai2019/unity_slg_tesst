@echo off
setlocal
chcp 65001 >nul
title 四境连图 - 玩家城
pushd "%~dp0" || exit /b 1
where py.exe >nul 2>&1
if errorlevel 1 (
    python -B "tools\web\launch_city.py"
) else (
    py -3 -B "tools\web\launch_city.py"
)
set "result=%errorlevel%"
popd
if not "%result%"=="0" (
    echo 启动失败，请检查上面的提示和 Python 3 环境。
    pause
)
exit /b %result%
