. (Join-Path $PSScriptRoot 'Common.ps1')
$app = Join-Path $env:LOCALAPPDATA 'Programs\antigravity\Antigravity.exe'
$agy = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.gemini\bin\agy.exe'
$integrity = [ordered]@{
    processRid = $null
    processBelowMedium = $null
    files = @()
    repairRequired = $null
    error = $null
}
$node = $null
try {
    if (-not ('PackageIntegrity' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot 'PackageIntegrity.cs') -ErrorAction Stop
    }
    $rid = [PackageIntegrity]::CurrentLevel()
    $integrity.processRid = '0x{0:X4}' -f $rid
    $integrity.processBelowMedium = $rid -lt 0x2000
    $entries = foreach ($relative in [PackageIntegrity]::Paths()) {
        try {
            $label = [PackageIntegrity]::FileLevel($Project, $relative)
            $effective = if ($null -eq $label) { 0x2000 } else { $label }
            [pscustomobject]@{
                path = $relative
                explicitRid = if ($null -ne $label) { '0x{0:X4}' -f $label }
                effectiveRid = '0x{0:X4}' -f $effective
                belowMedium = $effective -lt 0x2000
                status = if ($null -eq $label) { 'ImplicitMedium' } elseif ($label -lt 0x2000) { 'BelowMedium' } else { 'OK' }
                error = $null
            }
        }
        catch {
            [pscustomobject]@{
                path = $relative
                explicitRid = $null
                effectiveRid = $null
                belowMedium = $null
                status = 'Unknown'
                error = $_.Exception.GetBaseException().Message
            }
        }
    }
    $integrity.files = @($entries)
    $low = @($entries | Where-Object { $_.belowMedium -eq $true })
    $unknown = @($entries | Where-Object { $_.status -eq 'Unknown' })
    if ($low.Count -gt 0) {
        $integrity.repairRequired = $true
    } elseif ($unknown.Count -eq 0) {
        $integrity.repairRequired = $false
    }
    $nodeEntry = $entries | Where-Object { $_.path -eq 'runtime\node.exe' }
    if ($rid -ge 0x2000 -and $nodeEntry.belowMedium -eq $false) {
        $node = try { Find-Node } catch { $null }
    }
}
catch {
    $integrity.error = $_.Exception.GetBaseException().Message
}
[pscustomobject]@{
    os = [Environment]::OSVersion.VersionString
    nativeArchitecture = $env:PROCESSOR_ARCHITECTURE
    terminalSession = (Get-Process -Id $PID).SessionId
    interactive = [Environment]::UserInteractive
    antigravityAppVersion = if (Test-Path -LiteralPath $app) { (Get-Item -LiteralPath $app).VersionInfo.ProductVersion }
    antigravityCliVersion = if (Test-Path -LiteralPath $agy) { & $agy --version }
    node = $node
    frameworkRelease = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -ErrorAction SilentlyContinue).Release
    helper = Test-Path -LiteralPath (Join-Path $Project 'native\win-x64\dsh-cua-windows.exe')
    emergencyStop = Test-Path -LiteralPath (Join-Path $State 'STOP')
    integrity = [pscustomobject]$integrity
} | ConvertTo-Json -Depth 6
