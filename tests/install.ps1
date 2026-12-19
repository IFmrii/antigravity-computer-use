param([Parameter(Mandatory)][string]$Release)
$ErrorActionPreference = 'Stop'
$Release = (Resolve-Path -LiteralPath $Release).Path
$sandbox = Join-Path (Split-Path -Parent $PSScriptRoot) ('.cache\register-' + [Guid]::NewGuid().ToString('N'))
$settings = Join-Path $sandbox '.agents'
$target = Join-Path $settings 'mcp_config.json'
$skill = Join-Path $settings 'skills\antigravity-computer-use\SKILL.md'
$null = New-Item -ItemType Directory -Force $settings
$original = '{"mcpServers":{"existing":{"command":"existing-process","env":{"CUSTOM":"value"},"args":["some file"]}},"other":{"enabled":true}}'
[IO.File]::WriteAllText($target, $original)
function Invoke-RegistrationTest([string]$Action, [bool]$Expected) {
    $messages = & (Join-Path $Release "$Action.cmd") -Scope Workspace -Workspace $sandbox
    if ($LASTEXITCODE -ne 0) { throw "$Action failed. $messages" }
    $config = [IO.File]::ReadAllText($target) | ConvertFrom-Json
    if ($config.mcpServers.existing.env.CUSTOM -ne 'value' -or $config.mcpServers.existing.args[0] -ne 'some file' -or
        $config.other.enabled -ne $true) { throw 'The unrelated configuration changed.' }
    $entry = $config.mcpServers.'antigravity-computer-use'
    if ([bool]$entry -ne $Expected -or [IO.File]::Exists($skill) -ne $Expected) { throw 'MCP/skill registration mismatch.' }
    if ($Expected) {
        if ($entry.args[0] -ne (Join-Path $Release 'src\server.mjs') -or $entry.command -ne (Join-Path $Release 'runtime\node.exe')) {
            throw 'Registered paths do not target the extracted package.'
        }
    }
    [pscustomobject]@{ action=$Action; registered=$Expected; unrelatedEntryPreserved=$true } | ConvertTo-Json -Compress
}
Invoke-RegistrationTest 'Install' $true
$newSkill = [IO.File]::ReadAllBytes($skill)
$oldHash = '2C1EBC0AB0A9C77C5AB0E959536292FA566EA96B6A48019F26B0172B0675964B'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixtures\skill-1.1.0.md') -Destination $skill -Force
if ((Get-FileHash -LiteralPath $skill).Hash -ne $oldHash) {throw 'Unexpected 1.1.0 test fixture.'}
Invoke-RegistrationTest 'Install' $true
$saved = Get-ChildItem -LiteralPath (Join-Path $settings '.cua-backups') -Filter '*.previous'
if ($saved.Count -ne 1 -or (Get-FileHash -LiteralPath $saved.FullName).Hash -ne $oldHash -or
    (Get-FileHash -LiteralPath $skill).Hash -ne (Get-FileHash -LiteralPath (Join-Path $Release 'skills\antigravity-computer-use\SKILL.md')).Hash) {throw 'Skill migration verification failed.'}
[IO.File]::AppendAllText($skill,'Personal changes')
$edited = (Get-FileHash -LiteralPath $skill).Hash
$ignored = & (Join-Path $Release 'Install.cmd') -Scope Workspace -Workspace $sandbox 2>&1
if ($LASTEXITCODE -eq 0 -or (Get-FileHash -LiteralPath $skill).Hash -ne $edited) {throw 'User changes not protected.'}
[IO.File]::WriteAllBytes($skill,$newSkill)
[pscustomobject]@{ previousSkillMigrated=$true; previousSkillBackedUp=$true; personalEditsProtected=$true } | ConvertTo-Json -Compress
$backups = Get-ChildItem -LiteralPath (Join-Path $settings '.cua-backups') -Filter '*.json'
if (-not ($backups | Where-Object { [IO.File]::ReadAllText($_.FullName) -ceq $original })) { throw 'Missing original backup.' }
Invoke-RegistrationTest 'Install' $true
Invoke-RegistrationTest 'Uninstall' $false
Invoke-RegistrationTest 'Install' $true
Invoke-RegistrationTest 'Uninstall' $false
Invoke-RegistrationTest 'Uninstall' $false
[IO.File]::WriteAllText($target, '{"mcpServers":{"antigravity-computer-use":{"command":"another-owner"}}}')
$before = (Get-FileHash -LiteralPath $target).Hash
$errorOutput = & (Join-Path $Release 'Install.cmd') -Scope Workspace -Workspace $sandbox 2>&1
if ($LASTEXITCODE -eq 0 -or $before -ne (Get-FileHash -LiteralPath $target).Hash) { throw 'Collision was not refused.' }
[pscustomobject]@{ conflictingEntryRefused=$true; originalBackupVerified=$true } | ConvertTo-Json -Compress
