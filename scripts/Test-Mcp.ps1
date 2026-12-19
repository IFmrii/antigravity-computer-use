. (Join-Path $PSScriptRoot 'Common.ps1')
$node = Find-Node
& $node (Join-Path $Project 'tests\smoke.mjs')
exit $LASTEXITCODE
