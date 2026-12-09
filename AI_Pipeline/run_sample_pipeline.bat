@echo off
cd /d "%~dp0"
set YOLO_CONFIG_DIR=%~dp0.ultralytics
set "PY=%~dp0..\.conda_env\python.exe"
if not exist "%PY%" set "PY=python"
"%PY%" src\run_pipeline.py --scan ..\Data\RawScans\sample_room_01 --out ..\Data\Maps\test_pipeline_scene.json
pause
