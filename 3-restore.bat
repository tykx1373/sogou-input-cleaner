@echo off
setlocal
cd /d "%~dp0"
echo ==========================================================
echo  Sogou Input  -  RESTORE (undo cleanup)
echo.
echo  Copies removed components back and resets permissions.
echo  A UAC prompt will appear. Click "Yes".
echo  When it finishes, a result summary stays on screen.
echo ==========================================================
echo.
echo  Opening elevated window...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; try { $p = Start-Process -FilePath powershell.exe -Verb RunAs -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','%~dp0restore-sogou.ps1' -PassThru -Wait; exit $p.ExitCode } catch { exit 9 }"
set RC=%ERRORLEVEL%
if "%RC%"=="9" (
  echo.
  echo [NOT RUN] UAC was cancelled, or the elevated window could not start.
  echo          Nothing was changed on your system.
  echo.
  pause
  exit /b 9
)
if "%RC%"=="1" (
  echo.
  echo [FAILED] Administrator rights are required. Nothing was changed.
  echo.
  pause
  exit /b 1
)
exit /b 0
