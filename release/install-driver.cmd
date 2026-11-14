@echo off
rem Install WinRing0 kernel driver (one-time, auto-starts at boot)
net session >nul 2>&1
if %errorlevel% neq 0 (
  echo Requesting administrator privileges...
  powershell -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
copy /y "%~dp0WinRing0x64.sys" "%SystemRoot%\System32\drivers\" >nul
sc delete WinRing0_1_2_0 >nul 2>&1
sc create WinRing0_1_2_0 type= kernel start= system binPath= "%SystemRoot%\System32\drivers\WinRing0x64.sys"
sc start WinRing0_1_2_0
sc query WinRing0_1_2_0
echo.
echo Done. You can now run system-monitor.exe.
pause
