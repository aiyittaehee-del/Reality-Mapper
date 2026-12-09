@echo off
cd /d "%~dp0"
set YOLO_CONFIG_DIR=%~dp0.ultralytics
set "PY=%~dp0..\.conda_env\python.exe"
if not exist "%PY%" set "PY=python"
echo Starting Project Reality Mapper Phone Server on port 8000...
echo If Windows Firewall asks, allow Python on the network type this PC uses - Public or Private.
"%PY%" src\run_pipeline.py --serve --port 8000
pause
