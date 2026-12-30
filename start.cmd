@echo off
rem Builds Pyxie in Docker for this machine, starts it, and opens the board: start.cmd [repository] [Pyxie options]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build\start.ps1" %*
exit /b %ERRORLEVEL%
