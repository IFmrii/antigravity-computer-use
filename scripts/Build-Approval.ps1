param([string]$OutputDirectory, [switch]$Test)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) {
  if ($Test) { $OutputDirectory = Join-Path $root '.cache\approval-preview' }
  else { $OutputDirectory = Join-Path $root '.cache\native-win-x64' }
}
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$cache = Join-Path $root '.cache\tmp'
$null = New-Item -ItemType Directory -Force -Path $cache
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$flags = @('/nologo','/codepage:65001','/platform:x64','/optimize+',
  "/lib:$fx\WPF",'/r:PresentationFramework.dll','/r:PresentationCore.dll','/r:WindowsBase.dll',
  '/r:UIAutomationClient.dll','/r:UIAutomationTypes.dll',
  '/r:System.Xaml.dll','/r:System.Web.Extensions.dll',"/resource:$root\native\Approval.xaml,Approval.xaml",
  "/win32manifest:$root\native\Approval.manifest")
if ($Test) {
  $flags += @('/target:exe','/main:ApprovalTests',"/out:$OutputDirectory\approval-tests.exe","$root\tests\ApprovalTests.cs")
} else {
  $flags += @('/target:winexe',"/out:$OutputDirectory\cua-approval.exe")
}
$flags += "$root\native\Approval.cs"
$previousTemp=$env:TEMP
$previousTmp=$env:TMP
try {
    $env:TEMP=$cache
    $env:TMP=$cache
    & (Join-Path $fx 'csc.exe') @flags
    if ($LASTEXITCODE -ne 0) { throw 'Approval compilation failed.' }
} finally { $env:TEMP=$previousTemp; $env:TMP=$previousTmp }
