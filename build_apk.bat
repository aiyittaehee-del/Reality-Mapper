@echo off
rem Builds Build\RealityMapperScanner.apk without a phone or cable. Close the Unity Editor first.
set "UNITY=C:\Program Files\Unity\Hub\Editor\6000.0.84f1\Editor\Unity.exe"
set "PROJ=%~dp0Unity_Project"
if not exist "%~dp0Build" mkdir "%~dp0Build"
echo [1/2] Preparing project...
"%UNITY%" -batchmode -nographics -quit -projectPath "%PROJ%" -buildTarget Android -executeMethod RealityMapper.Editor.RealityMapperApkBuilder.Prepare -logFile "%~dp0Build\prepare.log" || goto :fail
echo [2/2] Building APK (first time 5-20 min)...
"%UNITY%" -batchmode -nographics -quit -projectPath "%PROJ%" -buildTarget Android -executeMethod RealityMapper.Editor.RealityMapperApkBuilder.Build -logFile "%~dp0Build\build.log" || goto :fail
echo DONE: Build\RealityMapperScanner.apk
if not "%1"=="--no-pause" pause
exit /b 0
:fail
echo FAILED. See Build\prepare.log and Build\build.log
if not "%1"=="--no-pause" pause
exit /b 1
