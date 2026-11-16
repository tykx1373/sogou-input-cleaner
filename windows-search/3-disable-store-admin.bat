@echo off
setlocal
cd /d "%~dp0"

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo Requesting administrator rights...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

set "KEY=HKLM\SOFTWARE\Policies\Microsoft\WindowsStore"

echo ==========================================================
echo  Microsoft Store  -  disable / re-enable
echo ==========================================================
echo.
echo  Disabling the Store removes the "Store" app suggestions
echo  from Windows search results. It stays gone because the
echo  Store client itself is what feeds those suggestions.
echo.
echo  Impact: the Store app will not open, and UWP apps can
echo  no longer be updated from it. Desktop programs are
echo  NOT affected.
echo.

reg query "%KEY%" /v RemoveWindowsStore >nul 2>&1
if %errorlevel% equ 0 (
    echo  Current state: DISABLED by policy
    echo.
    choice /c YN /n /m "  Re-enable the Store now? [Y/N] "
    if errorlevel 2 goto :end
    reg delete "%KEY%" /v RemoveWindowsStore /f >nul 2>&1
    if %errorlevel% equ 0 (
        echo.
        echo   OK      Store re-enabled. Sign out or restart to apply.
    ) else (
        echo.
        echo   FAILED  could not remove the policy value.
    )
) else (
    echo  Current state: enabled
    echo.
    choice /c YN /n /m "  Disable the Store now? [Y/N] "
    if errorlevel 2 goto :end
    reg add "%KEY%" /v RemoveWindowsStore /t REG_DWORD /d 1 /f >nul 2>&1
    if %errorlevel% equ 0 (
        echo.
        echo   OK      Store disabled. Sign out or restart, then search again.
    ) else (
        echo.
        echo   FAILED  could not write the policy value.
        echo           Antivirus / HIPS may be blocking registry writes.
    )
)

:end
echo.
pause
exit /b
