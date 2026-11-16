@echo off
setlocal
cd /d "%~dp0"
echo ==========================================================
echo  Sogou Input cleanup  -  KEEP auto-update (recommended)
echo.
echo  Removes bundled components and locks the Components
echo  folder so they cannot be reinstalled. Auto-update
echo  keeps working. Re-run this after any full upgrade.
echo.
echo  A UAC prompt will appear. Click "Yes".
echo ==========================================================
echo.
powershell -NoProfile -ExecutionPolicy Bypass -Command "$p = Start-Process -FilePath powershell.exe -Verb RunAs -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','%~dp0clean-sogou.ps1','-AllowUpdate' -PassThru -Wait; exit $p.ExitCode"
echo.
echo Finished. Log: log.txt
pause
