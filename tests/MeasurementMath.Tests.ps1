$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../scripts/MeasurementMath.ps1"
function Assert($condition) { if (-not $condition) { throw 'Measurement assertion failed' } }
Assert ((Get-NormalizedCpuPercent 2 10 4) -eq 5)
Assert ($null -eq (Get-NormalizedCpuPercent 2 0 4))
Assert ($null -eq (Get-NormalizedCpuPercent -1 10 4))
$stats = Get-SampleStatistics @(1,2,3,4)
Assert ($stats.Average -eq 2.5 -and $stats.Median -eq 2.5 -and $stats.P95 -eq 4 -and $stats.Maximum -eq 4)
Assert ($null -eq (Get-SampleStatistics @()))
$slot = Get-NextSamplingSlot 5 5 6.5
Assert ($slot.NextSeconds -eq 10 -and $slot.SkippedIntervals -eq 0)
$slot = Get-NextSamplingSlot 5 5 16
Assert ($slot.NextSeconds -eq 20 -and $slot.SkippedIntervals -eq 2)
. "$PSScriptRoot/../scripts/NetworkQualitySafety.ps1"
$local=[Net.IPAddress]::Parse('192.168.10.1'); $mask=[Net.IPAddress]::Parse('255.255.255.0')
Assert (Test-LocalSubnetPeer $local ([Net.IPAddress]::Parse('192.168.10.2')) $mask)
Assert (-not (Test-LocalSubnetPeer $local ([Net.IPAddress]::Parse('192.168.11.2')) $mask))
Assert (-not (Test-LocalSubnetPeer $local ([Net.IPAddress]::Parse('192.168.10.255')) $mask))
Assert (-not (Test-LocalSubnetPeer $local ([Net.IPAddress]::Parse('192.168.10.0')) $mask))
Assert (-not (Test-LocalSubnetPeer $local ([Net.IPAddress]::Parse('8.8.8.8')) $mask))
Assert (-not (Test-LocalSubnetPeer $local ([Net.IPAddress]::Parse('192.168.10.2')) ([Net.IPAddress]::Parse('255.0.255.0'))))
Write-Host 'PASS measurement math: CPU normalization, median and p95'

$samplePath = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + '.csv')
try {
    & "$PSScriptRoot/../scripts/Measure-PlayOnLAN.ps1" -ProcessId $PID -DurationSeconds 2 -IntervalSeconds 1 -Simulated -CsvPath $samplePath
    $rows = @(Import-Csv -LiteralPath $samplePath)
    Assert ($rows.Count -ge 1)
    Assert ($rows[0].Mode -eq 'Simulated')
    Assert ([double]$rows[0].WorkingSetBytes -gt 0)
    Assert ([double]$rows[0].PrivateCommittedBytes -gt 0)
    Assert ([double]::Parse($rows[0].ElapsedSeconds, [Globalization.CultureInfo]::InvariantCulture) -gt 0)
    Assert ($rows[0].ElapsedSeconds -notmatch ',')
    Assert ($null -ne $rows[0].PSObject.Properties['PrivateWorkingSetBytes'])
    Write-Host 'PASS sampler: simulated process, distinct memory fields and CSV'
} finally { if (Test-Path -LiteralPath $samplePath) { Remove-Item -LiteralPath $samplePath } }
try {
    & "$PSScriptRoot/../scripts/Test-SessionQuality.ps1" -SessionLocalAddress '8.8.8.8' -SessionPeerAddress '1.1.1.1' -ConfirmSessionPeer
    throw 'Public endpoints were accepted'
} catch { if ($_.Exception.Message -notlike '*private or link-local*') { throw } }
Write-Host 'PASS probe safety: public endpoints rejected before any network calls'

$probeScript = Get-Content -LiteralPath "$PSScriptRoot/../scripts/Test-SessionQuality.ps1" -Raw
$match = [regex]::Match($probeScript, '(?s)Add-Type -TypeDefinition @"\r?\n(.*?)\r?\n"@')
Assert $match.Success
Add-Type -TypeDefinition $match.Groups[1].Value
Write-Host 'PASS probe safety: subnet validation and native declarations compile; no packets sent'

$child = Start-Process -FilePath powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 2' -WindowStyle Hidden -PassThru
$terminationOutput = & "$PSScriptRoot/../scripts/Measure-PlayOnLAN.ps1" -ProcessId $child.Id -DurationSeconds 5 -IntervalSeconds 1 -Simulated 6>&1
Assert (($terminationOutput | Out-String) -match 'Process ended')
Write-Host 'PASS sampler: process termination is reported without fabricating samples'

function Get-CimInstance { param($ClassName,$Filter) Start-Sleep -Milliseconds 1200; throw 'Simulated counter delay' }
$slowPath = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + '.csv')
try {
    & "$PSScriptRoot/../scripts/Measure-PlayOnLAN.ps1" -ProcessId $PID -DurationSeconds 4 -IntervalSeconds 1 -Simulated -CsvPath $slowPath
    $slowRows = @(Import-Csv -LiteralPath $slowPath)
    Assert (@($slowRows | Where-Object { [int]$_.SkippedIntervals -gt 0 }).Count -gt 0)
    Assert (@($slowRows | Where-Object { [double]::Parse($_.PrivateCounterSeconds, [Globalization.CultureInfo]::InvariantCulture) -ge 1 }).Count -gt 0)
    Write-Host 'PASS sampler: slow counters report overhead and skip missed intervals'
} finally {
    Remove-Item Function:Get-CimInstance
    if (Test-Path -LiteralPath $slowPath) { Remove-Item -LiteralPath $slowPath }
}
