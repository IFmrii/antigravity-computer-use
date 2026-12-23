$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
$Key = 'antigravity-computer-use'
$State = if ($env:AG_CUA_STATE) { $env:AG_CUA_STATE } else { Join-Path $Project '.state' }
$Utf8 = [Text.UTF8Encoding]::new($false)

function Find-Node {
    $candidates = @((Join-Path $Project 'runtime\node.exe'))
    $candidates += @(Get-Command node.exe -All -ErrorAction SilentlyContinue | ForEach-Object Source)
    foreach ($candidate in $candidates) {
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        $output = (& $candidate --version).TrimStart('v')
        $version = $null
        if ([version]::TryParse($output, [ref]$version) -and
            (($version.Major -eq 24 -and $version -ge [version]'24.22.3') -or $version -ge [version]'26.13.1')) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }
    throw 'Node.js 24.22.3+ on the 24 line, or 26.13.1+, is required. Use the ZIP with the bundled runtime.'
}

