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
echo  Restore Windows Search online features to default
echo ==========================================================
echo.

set "WS=HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search"
set "EXPL=HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer"
set "UEXPL=HKCU\Software\Policies\Microsoft\Windows\Explorer"

call :delval "%WS%"    "ConnectedSearchUseWeb"
call :delval "%WS%"    "DisableWebSearch"
call :delval "%WS%"    "AllowCortana"
call :delval "%WS%"    "AllowCloudSearch"
call :delval "%WS%"    "EnableDynamicContentInWSB"
call :delval "%EXPL%"  "DisableSearchBoxSuggestions"
call :delval "%UEXPL%" "DisableSearchBoxSuggestions"

set "CDM=HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager"
call :delval "%CDM%" "SystemPaneSuggestionsEnabled"
call :delval "%CDM%" "SilentInstalledAppsEnabled"
call :delval "%CDM%" "SubscribedContent-338388Enabled"
call :delval "%CDM%" "SubscribedContent-338389Enabled"
call :delval "%CDM%" "SubscribedContent-353694Enabled"

reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings" /v "IsDynamicSearchBoxEnabled"     /t REG_DWORD /d 1 /f >nul 2>&1
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings" /v "IsDeviceSearchHistoryEnabled" /t REG_DWORD /d 1 /f >nul 2>&1
echo   OK      defaults restored

echo.
echo ----------------------------------------------------------
echo Done. Sign out / sign in for it to take effect.
echo ----------------------------------------------------------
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
