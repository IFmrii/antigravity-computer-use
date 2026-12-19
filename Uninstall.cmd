@echo off
setlocal
if not exist "%~dp0runtime\node.exe" (
    echo Extract the Windows release ZIP in dist first.
    exit /b 1
)
"%~dp0native\win-x64\cua-register.exe" uninstall %*
set "RC=%errorlevel%"
if "%~1"=="" if not defined AG_CUA_QUIET pause
exit /b %RC%
