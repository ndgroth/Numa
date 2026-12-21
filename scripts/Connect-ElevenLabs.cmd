@echo off
setlocal
pwsh.exe -NoProfile -File "%~dp0Test-ElevenLabs.ps1"
if errorlevel 1 (
    echo Numa could not verify the connection. Check the message above.
    pause
    exit /b 1
)
echo Save any work in the reader before restarting. Restart Book Studio separately if it is open.
choice /C YN /M "Start or restart the local Numa reader now"
if "%ERRORLEVEL%"=="1" (
    pwsh.exe -NoProfile -File "%~dp0Start-Local.ps1" -Background -RestartReader
    if errorlevel 1 echo The reader did not restart. Your User Secrets are unchanged.
)
pause
