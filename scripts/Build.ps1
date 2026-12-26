param([switch]$UsePreparedRuntime, [switch]$KeepStaging)
. (Join-Path $PSScriptRoot 'Common.ps1')
$cache = Join-Path $Project '.cache'
$runtime = Join-Path $cache 'runtime'
$nativeOut = Join-Path $cache 'native-win-x64'
$null = New-Item -ItemType Directory -Force -Path $cache,$runtime
foreach ($folder in @('tmp','npm','dotnet','nuget','nuget-http','nuget-scratch')) {
    $null = New-Item -ItemType Directory -Force -Path (Join-Path $cache $folder)
}
$env:TEMP = Join-Path $cache 'tmp'
$env:TMP = $env:TEMP
$env:DOTNET_CLI_HOME = Join-Path $cache 'dotnet'
$env:NUGET_PACKAGES = Join-Path $cache 'nuget'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $cache 'nuget-http'
$env:NUGET_SCRATCH = Join-Path $cache 'nuget-scratch'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:npm_config_cache = Join-Path $cache 'npm'
$env:npm_config_update_notifier = 'false'

$node = Get-Content -LiteralPath (Join-Path $Project 'config\node-win-x64.json') -Raw | ConvertFrom-Json
$nodeBase = "node-v$($node.version)-win-x64"
$nodeDir = Join-Path $cache "node\$nodeBase"
$nodeExecutable = Join-Path $nodeDir 'node.exe'
if (-not (Test-Path -LiteralPath $nodeExecutable)) {
    $nodeCache = Join-Path $cache 'node'
    $null = New-Item -ItemType Directory -Force -Path $nodeCache
    $bundle = Join-Path $nodeCache "$nodeBase.zip"
    if (-not (Test-Path -LiteralPath $bundle)) {
        & curl.exe --fail --location --max-time 180 --output $bundle "https://nodejs.org/dist/v$($node.version)/$nodeBase.zip"
        if ($LASTEXITCODE -ne 0) { throw 'Official Node.js download failed.' }
    }
    if ((Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash -ne $node.archiveSha256) {
        throw 'Node.js archive checksum mismatch.'
    }
    Expand-Archive -LiteralPath $bundle -DestinationPath $nodeCache -Force
}
if ((Get-FileHash -LiteralPath $nodeExecutable -Algorithm SHA256).Hash -ne $node.executableSha256) { throw 'node.exe checksum mismatch.' }

$locked = Join-Path $Project 'config\runtime-lock.json'
if (-not $UsePreparedRuntime) {
    [IO.File]::WriteAllText((Join-Path $runtime 'package.json'),
        '{"name":"antigravity-cua-runtime","version":"1.0.0","private":true,"dependencies":{"@deepseek-ai/dsh":"0.3.0-rc.3"}}', $Utf8)
    Copy-Item -LiteralPath $locked -Destination (Join-Path $runtime 'package-lock.json') -Force
    & $nodeExecutable (Join-Path $nodeDir 'node_modules\npm\bin\npm-cli.js') --prefix $runtime ci --omit=dev --ignore-scripts --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { throw 'Locked npm dependency installation failed.' }
}
if ((Get-FileHash -LiteralPath (Join-Path $runtime 'package-lock.json')).Hash -ne (Get-FileHash -LiteralPath $locked).Hash) {
    throw 'Runtime lock does not match the release lock.'
}

function Assert-NoReparsePoint([string]$TargetPath, [switch]$Recurse) {
    $cur = $TargetPath
    while ($cur -and ($cur.Length -ge $Project.Length)) {
        if (Test-Path -LiteralPath $cur) {
            if (((Get-Item -LiteralPath $cur -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing reparse point path: $cur"
            }
        }
        $parent = Split-Path -Parent $cur
        if (-not $parent -or $parent -eq $cur) { break }
        $cur = $parent
    }
    if ($Recurse -and (Test-Path -LiteralPath $TargetPath)) {
        foreach ($sub in (Get-ChildItem -LiteralPath $TargetPath -Recurse -Force)) {
            if (($sub.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing reparse point inside directory: $($sub.FullName)"
            }
        }
    }
}

$prodNative = Join-Path $Project 'native\win-x64'
Assert-NoReparsePoint $nativeOut -Recurse
Assert-NoReparsePoint $prodNative -Recurse

$src = Join-Path $Project 'native\upstream\windows\entry\CuaWindows.csproj'
& dotnet publish $src -c Release -r win-x64 -o $nativeOut --disable-build-servers -p:RestoreLockedMode=true -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Windows native helper build failed.' }
& (Join-Path $PSScriptRoot 'Build-Approval.ps1') -OutputDirectory $nativeOut
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /optimize+ /target:winexe /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$nativeOut\cua-preview.exe" (Join-Path $Project 'native\Preview.cs')
if ($LASTEXITCODE -ne 0) { throw 'Local preview build failed.' }
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /optimize+ /target:exe /platform:x64 /codepage:65001 "/out:$nativeOut\cua-register.exe" (Join-Path $Project 'native\Registration.cs') (Join-Path $Project 'scripts\PackageIntegrity.cs')
if ($LASTEXITCODE -ne 0) { throw 'Native installer build failed.' }
Assert-NoReparsePoint $nativeOut -Recurse
$strayTest = Join-Path $nativeOut 'approval-tests.exe'
if (Test-Path -LiteralPath $strayTest) {
    Remove-Item -LiteralPath $strayTest -Force -ErrorAction Stop
    if (Test-Path -LiteralPath $strayTest) { throw 'Failed to remove approval-tests.exe from native output.' }
}
$manifest = Get-Content -LiteralPath (Join-Path $runtime 'node_modules\@deepseek-ai\dsh\package.json') -Raw | ConvertFrom-Json
if ($manifest.version -ne '0.3.0-rc.3') { throw 'Mismatched DSH build.' }

$null = New-Item -ItemType Directory -Force -Path $prodNative
Assert-NoReparsePoint $prodNative -Recurse
$nativeFiles = Get-ChildItem -LiteralPath $nativeOut -Recurse -File -Force
$expectedRel = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($nf in $nativeFiles) {
    if ($nf.Name -ieq 'approval-tests.exe') { throw 'Test binary must not exist in native release output.' }
    $rel = $nf.FullName.Substring($nativeOut.Length + 1)
    $null = $expectedRel.Add($rel)
    $dest = Join-Path $prodNative $rel
    $destDir = Split-Path -Parent $dest
    if (-not (Test-Path -LiteralPath $destDir)) { $null = New-Item -ItemType Directory -Force -Path $destDir }
    Copy-Item -LiteralPath $nf.FullName -Destination $dest -Force -ErrorAction Stop
}
foreach ($pf in (Get-ChildItem -LiteralPath $prodNative -Recurse -File -Force)) {
    $rel = $pf.FullName.Substring($prodNative.Length + 1)
    if (-not $expectedRel.Contains($rel)) {
        Remove-Item -LiteralPath $pf.FullName -Force -ErrorAction Stop
    }
}
$prodFiles = Get-ChildItem -LiteralPath $prodNative -Recurse -File -Force
if ($prodFiles.Count -ne $nativeFiles.Count) {
    throw "Dual-path native count mismatch: prod=$($prodFiles.Count) cache=$($nativeFiles.Count)"
}
foreach ($nf in $nativeFiles) {
    $rel = $nf.FullName.Substring($nativeOut.Length + 1)
    $dest = Join-Path $prodNative $rel
    if (-not (Test-Path -LiteralPath $dest)) { throw "Dual-path native missing file: $rel" }
    $h1 = (Get-FileHash -LiteralPath $nf.FullName -Algorithm SHA256).Hash
    $h2 = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
    if ($h1 -ne $h2) { throw "Dual-path native SHA-256 mismatch: $rel" }
}

$stage = Join-Path $cache ('package-' + [Guid]::NewGuid().ToString('N'))
$release = Join-Path $stage $Key
$null = New-Item -ItemType Directory -Force $release
foreach ($folder in @('src','skills','docs','assets')) {
    Copy-Item -LiteralPath (Join-Path $Project $folder) -Destination $release -Recurse
}
foreach ($folder in @('tests','scripts')) {
    $null = New-Item -ItemType Directory -Path (Join-Path $release $folder)
}
foreach ($file in @('client.mjs','smoke.mjs','policy.test.mjs','status.mjs')) {
    Copy-Item -LiteralPath (Join-Path $Project "tests\$file") -Destination (Join-Path $release 'tests')
}
foreach ($file in @('Common.ps1','PackageIntegrity.cs','Check-Environment.ps1','Diagnose.ps1','Test-Mcp.ps1','Install.ps1','Uninstall.ps1','Stop.ps1','Resume.ps1','register.mjs')) {
    Copy-Item -LiteralPath (Join-Path $Project "scripts\$file") -Destination (Join-Path $release 'scripts')
}
foreach ($file in @('README.md','LICENSE','THIRD_PARTY_NOTICES.md','plugin.json','Install.cmd','Uninstall.cmd','Stop.cmd','Resume.cmd')) {
    Copy-Item -LiteralPath (Join-Path $Project $file) -Destination $release
}
Copy-Item -LiteralPath (Join-Path $Project 'config\mcp_config.json') -Destination (Join-Path $release 'mcp_config.json')
$null = New-Item -ItemType Directory -Force -Path (Join-Path $release 'vendor'),(Join-Path $release 'runtime'),(Join-Path $release 'native')
foreach ($file in @('acorn.mjs','ACORN_LICENSE','DEEPSEEK_THIRD_PARTY_NOTICES.md','WINDOWS_API_CODE_PACK_LICENSE.md','DOTNET_LICENSE.txt')) {
    Copy-Item -LiteralPath (Join-Path $Project "vendor\$file") -Destination (Join-Path $release 'vendor')
}
Copy-Item -LiteralPath $nativeOut -Destination (Join-Path $release 'native\win-x64') -Recurse
Copy-Item -LiteralPath $nodeExecutable -Destination (Join-Path $release 'runtime\node.exe')
Copy-Item -LiteralPath (Join-Path $nodeDir 'LICENSE') -Destination (Join-Path $release 'runtime\NODE_LICENSE')
& robocopy.exe (Join-Path $runtime 'node_modules') (Join-Path $release 'runtime\node_modules') /E /NFL /NDL /NJH /NJS /NP /R:1 /W:1 /XD libreoffice-kit-win32-x64 sherpa-onnx-win-x64 (Join-Path $runtime 'node_modules\@deepseek-ai\dsh-experimental-inspector\lib\devtools') /XF *.js.map *.d.ts.map *.pdb
if ($LASTEXITCODE -ge 8) { throw 'Failed to stage locked runtime files.' }
$bridge = Join-Path $release 'runtime/node_modules/@deepseek-ai/dsh-cua/lib/bridge.js'
$js = [IO.File]::ReadAllText($bridge,$Utf8)
$anchor = 'sessionLocked: z.boolean().nullable(),'
if ($js.IndexOf($anchor) -lt 0 -or $js.IndexOf($anchor) -ne $js.LastIndexOf($anchor)) { throw 'Unexpected bridge schema' }
$schema = 'diagnostics: z.object({enumTotal: z.number().int(), eligibleCount: z.number().int(), openDenied: z.number().int(), processNameFallback: z.number().int(), aumidFallback: z.number().int(), resolvedCount: z.number().int(), internalExcluded: z.number().int(), jobUiRestrictions: z.number().int()}).optional(),'
if (-not $js.Contains($schema)) {
    [IO.File]::WriteAllText($bridge,$js.Replace($anchor,$anchor + [char]10 + [char]9 + $schema),$Utf8)
}
Copy-Item -LiteralPath $locked -Destination (Join-Path $release 'runtime\package-lock.json')

$dist = Join-Path $Project 'dist'
$null = New-Item -ItemType Directory -Force $dist
$target = Join-Path $dist 'antigravity-computer-use-1.4.0-win-x64.zip'
$tempZip = Join-Path $stage 'release.zip'
& tar.exe -a -cf $tempZip -C $stage $Key
if ($LASTEXITCODE -ne 0) { throw 'Failed to archive release.' }
Move-Item -LiteralPath $tempZip -Destination $target -Force
$checksum = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$target.sha256", "$checksum  $([IO.Path]::GetFileName($target))`n", $Utf8)
Write-Host "Package: $target"
if ($KeepStaging) {
    Write-Host "Staging directory: $release"
} else {
    try {
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction Stop
    } catch {
        Write-Warning "Failed to clean staging directory ${stage}: $($_.Exception.Message)"
    }
}
