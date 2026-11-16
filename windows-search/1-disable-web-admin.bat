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
echo  Disable web / cloud results in Windows Search
echo ==========================================================
echo.

set "WS=HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search"
set "EXPL=HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer"
set "UEXPL=HKCU\Software\Policies\Microsoft\Windows\Explorer"

call :setval "%WS%"    "ConnectedSearchUseWeb"       0 "no web results in search"
call :setval "%WS%"    "DisableWebSearch"            1 "disable web search"
call :setval "%WS%"    "AllowCloudSearch"            0 "no cloud content search"
call :setval "%EXPL%"  "DisableSearchBoxSuggestions" 1 "no search box suggestions, machine"
call :setval "%UEXPL%" "DisableSearchBoxSuggestions" 1 "no search box suggestions, user"

echo.
echo ----------------------------------------------------------
echo Done. Sign out / sign in for policy changes to apply.
echo Local file, app and settings search keep working.
echo To undo: run 2-restore-web-admin.bat
echo ----------------------------------------------------------
echo.
pause
exit /b

:setval
reg add "%~1" /v "%~2" /t REG_DWORD /d %~3 /f >nul 2>&1
if %errorlevel% equ 0 (
    echo   OK      %~2 = %~3   ^(%~4^)
) else (
    echo   FAILED  %~2        ^(%~4^)
)
exit /b
