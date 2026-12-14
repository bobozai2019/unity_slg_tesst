@echo off
cd /d "%~dp0"
python -B tools\web\launch_terrain_lab.py
if errorlevel 1 pause
