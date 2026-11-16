@echo off
setlocal
cd /d "%~dp0"
echo ==========================================================
echo  Sogou Input cleanup  -  BLOCK auto-update (strict)
echo.
echo  Removes bundled components, locks the Components
echo  folder, and denies execution of the updater/installer.
echo.
echo  A UAC prompt will appear. Click "Yes".
echo ==========================================================
echo.
powershell -NoProfile -ExecutionPolicy Bypass -Command "$p = Start-Process -FilePath powershell.exe -Verb RunAs -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','%~dp0clean-sogou.ps1' -PassThru -Wait; exit $p.ExitCode"
echo.
echo Finished. Log: log.txt
pause
