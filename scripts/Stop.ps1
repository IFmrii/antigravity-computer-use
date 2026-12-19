. (Join-Path $PSScriptRoot 'Common.ps1')
$null = New-Item -ItemType Directory -Force -Path $State
[IO.File]::WriteAllText((Join-Path $State 'STOP'), "Emergency stop`n", $Utf8)
Write-Host 'Computer Use stopped. New MCP connections remain blocked until Resume.ps1.'
