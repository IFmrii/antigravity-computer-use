param(
    [ValidateSet('Workspace','Global')][string]$Scope = 'Workspace',
    [string]$Workspace = (Get-Location).Path
)
. (Join-Path $PSScriptRoot 'Common.ps1')
& (Join-Path $Project 'Uninstall.cmd') -Scope $Scope -Workspace $Workspace
exit $LASTEXITCODE
