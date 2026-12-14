@echo off
python -B "%~dp0tools\web\launch_battle.py" --field
if errorlevel 1 pause
