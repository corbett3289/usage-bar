@echo off
setlocal
if exist "%~dp0bin\UsageBar.exe" if exist "%~dp0bin\ClaudeStatusline.exe" goto launch
call "%~dp0Build-UsageBar.cmd"
if errorlevel 1 (
    pause
    exit /b 1
)
:launch
start "" "%~dp0bin\UsageBar.exe"
