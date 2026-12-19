. (Join-Path $PSScriptRoot 'Common.ps1')
$cache = Join-Path $Project '.cache'
$env:DOTNET_CLI_HOME = Join-Path $cache 'dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:NUGET_PACKAGES = Join-Path $cache 'nuget'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $cache 'nuget-http'
$env:NUGET_SCRATCH = Join-Path $cache 'nuget-scratch'
$env:TEMP = Join-Path $cache 'tmp'
$env:TMP = $env:TEMP
$null = New-Item -ItemType Directory -Force -Path $env:TEMP
& dotnet publish (Join-Path $Project 'native\upstream\windows\desktop-tests\DesktopFixture.csproj') -c Release -r win-x64 --no-self-contained -o (Join-Path $cache 'desktop-fixture') --disable-build-servers -p:RestoreLockedMode=true -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Fixture build failed.' }
