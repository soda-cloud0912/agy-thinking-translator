@echo off
chcp 65001 >nul
wscript.exe //nologo "%~dp0scripts\launch-hidden.vbs"
exit /b 0
