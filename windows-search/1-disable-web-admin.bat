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
echo  Disable online content in Windows Search  (machine policy)
echo ==========================================================
echo.

set "WS=HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search"
set "EXPL=HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer"
set "UEXPL=HKCU\Software\Policies\Microsoft\Windows\Explorer"
set "USET=HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings"

call :setval "%WS%"    "ConnectedSearchUseWeb"       0 "no web results in search"
call :setval "%WS%"    "DisableWebSearch"            1 "disable web search"
call :setval "%WS%"    "AllowCortana"                0 "disable cortana"
call :setval "%WS%"    "AllowCloudSearch"            0 "no cloud content search"
call :setval "%WS%"    "EnableDynamicContentInWSB"   0 "no dynamic content"
call :setval "%EXPL%"  "DisableSearchBoxSuggestions" 1 "no suggestions, machine-wide"
call :setval "%UEXPL%" "DisableSearchBoxSuggestions" 1 "no suggestions, user-level"
call :setval "%USET%"  "IsDynamicSearchBoxEnabled"   0 "no search highlights"
call :setval "%USET%"  "IsDeviceSearchHistoryEnabled" 0 "no search history"

echo.
echo --- app suggestion sources ---
set "CDM=HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager"
call :setval "%CDM%" "SystemPaneSuggestionsEnabled"     0 "no suggestions in Settings"
call :setval "%CDM%" "SilentInstalledAppsEnabled"       0 "no silent app installs"
call :setval "%CDM%" "SubscribedContent-338388Enabled"  0 "no Start menu suggestions"
call :setval "%CDM%" "SubscribedContent-338389Enabled"  0 "no Settings app suggestions"
call :setval "%CDM%" "SubscribedContent-353694Enabled"  0 "no tips"

echo.
echo ----------------------------------------------------------
echo Done. Sign out / sign in, or restart Explorer, to apply.
echo Local file, app and settings search keep working.
echo To undo: run 4-restore-search-web-admin.bat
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
