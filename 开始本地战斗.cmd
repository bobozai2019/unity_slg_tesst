@echo off
python -B "%~dp0tools\web\launch_battle.py"
if errorlevel 1 pause
