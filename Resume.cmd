@echo off
setlocal
if not exist "%~dp0runtime\node.exe" (
    echo Extract the Windows release ZIP in dist first.
    exit /b 1
)
"%~dp0runtime\node.exe" "%~dp0scripts\register.mjs" resume %*
exit /b %errorlevel%
