@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not exist "%~dp0runtime\node.exe" (
    call :restore
    if errorlevel 1 goto failed
)
"%~dp0native\win-x64\cua-register.exe" install %*
set "CUA_REGISTER_EXIT=%ERRORLEVEL%"
if "%CUA_REGISTER_EXIT%"=="12" goto lowintegrity
if not "%CUA_REGISTER_EXIT%"=="0" goto failed
echo Open Antigravity - Customizations - Installed - MCP Servers and check antigravity-computer-use.
if "%~1"=="" if not defined AG_CUA_QUIET pause
exit /b 0

:restore
set "ARCHIVE=%~dp0dist\antigravity-computer-use-1.3.0-win-x64.zip"
if not exist "%ARCHIVE%.sha256" goto incomplete
if not exist "%ARCHIVE%" goto incomplete
if exist "%~dp0runtime" goto incomplete
if exist "%~dp0native\win-x64" goto incomplete
echo Checking the bundled release. Please keep this window open.
set "DIGEST="
for /f "usebackq tokens=1" %%H in ("%ARCHIVE%.sha256") do set "DIGEST=%%H"
if not defined DIGEST goto incomplete
"%SystemRoot%\System32\certutil.exe" -hashfile "%ARCHIVE%" SHA256 | "%SystemRoot%\System32\findstr.exe" /i /x /l /c:"%DIGEST%" >nul
if errorlevel 1 (
    echo Release verification failed. Extract a verified Windows ZIP into a new folder.
    exit /b 1
)
echo Extracting the Windows runtime. This may take a few minutes.
"%SystemRoot%\System32\tar.exe" -xf "%ARCHIVE%" -C "%~dp0." --strip-components 1 antigravity-computer-use/runtime antigravity-computer-use/native/win-x64
if errorlevel 1 exit /b 1
exit /b 0

:incomplete
echo Missing or incomplete runtime. Extract the full Windows ZIP and run Install.cmd from there.
exit /b 1

:lowintegrity
echo.
echo The CUA installer is running at Low Integrity.
echo Check the Mandatory Label inherited by the package.
echo Extract a verified release into a normal user folder,
echo or repair the five executable labels from a trusted
echo Medium Integrity PowerShell session and retry.
echo Administrator privileges are not required.
if "%~1"=="" if not defined AG_CUA_QUIET pause
exit /b 12

:failed
echo Installation failed. See the message above.
if "%~1"=="" if not defined AG_CUA_QUIET pause
exit /b 1
