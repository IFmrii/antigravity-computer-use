. (Join-Path $PSScriptRoot 'Common.ps1')
$app = Join-Path $env:LOCALAPPDATA 'Programs\antigravity\Antigravity.exe'
$agy = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.gemini\bin\agy.exe'
$node = try { Find-Node } catch { $null }
[pscustomobject]@{
    os = [Environment]::OSVersion.VersionString
    nativeArchitecture = $env:PROCESSOR_ARCHITECTURE
    terminalSession = (Get-Process -Id $PID).SessionId
    interactive = [Environment]::UserInteractive
    antigravityAppVersion = if (Test-Path -LiteralPath $app) { (Get-Item -LiteralPath $app).VersionInfo.ProductVersion }
    antigravityCliVersion = if (Test-Path -LiteralPath $agy) { & $agy --version }
    node = $node
    frameworkRelease = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue).Release
    helper = Test-Path -LiteralPath (Join-Path $Project 'native\win-x64\dsh-cua-windows.exe')
    emergencyStop = Test-Path -LiteralPath (Join-Path $State 'STOP')
} | ConvertTo-Json
