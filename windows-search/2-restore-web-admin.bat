@echo off
setlocal
cd /d "%~dp0"

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo Requesting administrator rights...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ==========================================================
echo  Restore Windows Search web results to default
echo ==========================================================
echo.

set "WS=HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search"
set "EXPL=HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer"
set "UEXPL=HKCU\Software\Policies\Microsoft\Windows\Explorer"

call :delval "%WS%"    "ConnectedSearchUseWeb"
call :delval "%WS%"    "DisableWebSearch"
call :delval "%WS%"    "AllowCloudSearch"
call :delval "%EXPL%"  "DisableSearchBoxSuggestions"
call :delval "%UEXPL%" "DisableSearchBoxSuggestions"

echo.
echo Done. Sign out / sign in for it to take effect.
echo.
pause
exit /b

:delval
reg delete "%~1" /v "%~2" /f >nul 2>&1
if %errorlevel% equ 0 (
    echo   OK      removed %~2
) else (
    echo   SKIP    %~2 not present
)
exit /b
