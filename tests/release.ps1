param([Parameter(Mandatory)][string]$Release)
$ErrorActionPreference = 'Stop'
$base = (Resolve-Path -LiteralPath $Release).Path
$root = Split-Path -Parent $PSScriptRoot
$node = Join-Path $base 'runtime\node.exe'
$cli = Join-Path $base 'runtime\node_modules\@deepseek-ai\dsh\lib\bin.js'
$helper = Join-Path $base 'native\win-x64\dsh-cua-windows.exe'
$agy = Join-Path $env:USERPROFILE '.gemini\bin\agy.exe'
function Write-Verification([string]$Check) {
    [pscustomobject]@{check=$Check;pass=$true} | ConvertTo-Json -Compress
}
$hash = (Get-Content -LiteralPath (Join-Path $root 'config\node-win-x64.json') -Raw | ConvertFrom-Json).executableSha256
if ((Get-FileHash -LiteralPath $node).Hash -ne $hash) { throw 'Node integrity failure' }
foreach ($name in @('cua-approval.exe','cua-preview.exe','cua-register.exe','dsh-cua-windows.exe','CuaProtocol.dll')) {
  $original = Join-Path $root ".cache\native-win-x64\$name"
  if (-not (Test-Path -LiteralPath $original)) { $original = Join-Path $root "native\win-x64\$name" }
  if ((Get-FileHash -LiteralPath (Join-Path $base "native\win-x64\$name")).Hash -ne
      (Get-FileHash -LiteralPath $original).Hash) { throw "Native mismatch: $name" }
}
Write-Verification 'Bundled Node and native file hashes'
$validation = & $agy plugin validate $base --strict --json
if ($LASTEXITCODE -ne 0) { throw 'Plugin validation failed' }
$plugin = $validation | ConvertFrom-Json
if ($plugin.components.skills -ne 1 -or $plugin.components.mcpServers -ne 1 -or $plugin.findings.Count) { throw 'Plugin components or findings' }
Write-Verification 'Antigravity plugin validate --strict without findings'
& (Join-Path $PSScriptRoot 'install.ps1') -Release $base
& $node (Join-Path $base 'tests\smoke.mjs') --cancel
if ($LASTEXITCODE -ne 0) { throw 'Adapter smoke test failed.' }
& $node (Join-Path $base 'tests\smoke.mjs') $cli $helper
if ($LASTEXITCODE -ne 0) { throw 'Packaged provider capabilities failed.' }
Write-Verification 'Bundled provider real getCapabilities'
& $node (Join-Path $PSScriptRoot 'stop.mjs') $base
if ($LASTEXITCODE -ne 0) { throw 'Service shutdown failed.' }
& $node (Join-Path $PSScriptRoot 'antigravity-acp.mjs') $agy (Join-Path $base 'src\launch.mjs')
if ($LASTEXITCODE -ne 0) { throw 'Antigravity ACP verification incomplete. Check the session/new and generated schema results separately.' }
Write-Verification 'Antigravity CLI ACP discovery via packaged launcher'
