@echo off
setlocal
set "PSModulePath="
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Start-TV.ps1" -Pair
pause
