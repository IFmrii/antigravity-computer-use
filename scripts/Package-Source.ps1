. (Join-Path $PSScriptRoot 'Common.ps1')
$dist = Join-Path $Project 'dist'
$null = New-Item -ItemType Directory -Force -Path $dist
$src = Join-Path $dist 'antigravity-computer-use-1.2.0-source.zip'
$parts = @('.gitignore','.gitattributes','README.md','CHANGELOG.md','LICENSE','THIRD_PARTY_NOTICES.md','plugin.json','mcp_config.json','Install.cmd','Uninstall.cmd','Stop.cmd','Resume.cmd','assets','config','docs','native','scripts','skills','src','tests','vendor')
& tar.exe -a -cf $src --exclude '.build' --exclude '.cache' --exclude '.state' --exclude 'native/win-x64' -C $Project @parts
if ($LASTEXITCODE -ne 0) { throw 'Source archive failed.' }
$names = & tar.exe -tf $src
if ($LASTEXITCODE -ne 0 -or ($names -match '(^|/)(\.cache|\.build|\.state|node_modules)/')) { throw 'Unexpected cache in source archive.' }
if ($names -notcontains 'src/server.mjs' -or $names -notcontains 'native/upstream/windows/entry/SharedJob.cs') { throw 'Source archive incomplete.' }
$artifacts = Get-ChildItem -LiteralPath $dist -File | Where-Object { $_.Name -match '\.(zip|tar.gz)$' }
$checks = foreach ($item in $artifacts) {
    $digest = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest  $($item.Name)"
}
[IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'), [string[]]$checks, $Utf8)
$checks
