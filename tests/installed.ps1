param([string]$Installation = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$root = (Resolve-Path -LiteralPath $Installation).Path
$name = 'antigravity-computer-use'
$homeDir = Join-Path $env:USERPROFILE '.gemini'
$settings = Join-Path $homeDir 'config'
$entry = (Get-Content -Raw -LiteralPath (Join-Path $settings 'mcp_config.json') | ConvertFrom-Json).mcpServers.$name
if ($entry.command -ne (Join-Path $root 'runtime\node.exe') -or $entry.args[0] -ne (Join-Path $root 'src\server.mjs')) {
    throw 'The global entry is absent or targets another installation.'
}
$relative = "skills\$name\SKILL.md"
if ((Get-FileHash -LiteralPath (Join-Path $root $relative)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $settings $relative)).Hash) {
    throw 'The registered Skill differs from the installed source.'
}
$schemaDir = Join-Path $homeDir "antigravity\mcp\$name"
$names = @('cua_get_api_reference','cua_reset','cua_run_code')
$tools = foreach ($tool in $names) {
    $file = Get-Item -LiteralPath (Join-Path $schemaDir "$tool.json")
    $definition = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json
    if ($entry.enabledTools -notcontains $tool -or $definition.name -ne $tool -or $definition.parameters.type -ne 'object') {
        throw "Missing or unexpected desktop schema for $tool."
    }
    if ($tool -eq 'cua_run_code' -and $definition.parameters.properties.code.maxLength -ne 3500) {
        throw 'Unexpected program length limit in the desktop schema.'
    }
    [ordered]@{name=$tool;writtenUtc=$file.LastWriteTimeUtc.ToString('o')}
}
[ordered]@{check='Installed global configuration, Skill and desktop schema files';pass=$true;tools=$tools} | ConvertTo-Json -Compress -Depth 5
