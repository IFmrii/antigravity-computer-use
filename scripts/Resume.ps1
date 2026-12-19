. (Join-Path $PSScriptRoot 'Common.ps1')
[IO.File]::Delete((Join-Path $State 'STOP'))
Write-Host 'Emergency stop cleared. Restart the Computer Use MCP server in Antigravity.'
