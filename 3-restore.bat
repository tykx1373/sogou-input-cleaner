@echo off
setlocal
cd /d "%~dp0"
echo ==========================================================
echo  Sogou Input  -  RESTORE (undo cleanup)
echo.
echo  Copies all removed components back and resets file
echo  permissions to normal. Requires backup\ to exist.
echo.
echo  A UAC prompt will appear. Click "Yes".
echo ==========================================================
echo.
powershell -NoProfile -ExecutionPolicy Bypass -Command "$p = Start-Process -FilePath powershell.exe -Verb RunAs -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','%~dp0restore-sogou.ps1' -PassThru -Wait; exit $p.ExitCode"
echo.
echo Finished. Log: restore-log.txt
pause
