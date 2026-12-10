[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateRange(1,2147483647)][int]$ProcessId,
    [ValidateRange(2,86400)][int]$DurationSeconds = 60,
    [ValidateRange(1,3600)][int]$IntervalSeconds = 5,
    [string]$CsvPath,
    [switch]$IncludeGpu,
    [switch]$Simulated
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/MeasurementMath.ps1"
$targetProcess = Get-Process -Id $ProcessId -ErrorAction Stop
if (-not $Simulated -and $targetProcess.ProcessName -ne 'PlayOnLAN.Desktop') { throw 'Select a PlayOnLAN.Desktop process, or use -Simulated for a non-gaming test.' }
$identity = $targetProcess.StartTime.ToUniversalTime()
if (-not ('PlayOnLanProcessor' -as [type])) {
    Add-Type -TypeDefinition 'using System.Runtime.InteropServices; public static class PlayOnLanProcessor { [DllImport("kernel32.dll")] public static extern uint GetActiveProcessorCount(ushort group); }'
}
$logical = [int][PlayOnLanProcessor]::GetActiveProcessorCount([uint16]65535)
if ($logical -le 0) { throw 'Windows did not report the system logical processor count; CPU normalization is unavailable.' }
$clock = [Diagnostics.Stopwatch]::StartNew()
$previousElapsed = $clock.Elapsed.TotalSeconds
$previousCpu = $targetProcess.TotalProcessorTime.TotalSeconds
$records = [Collections.Generic.List[object]]::new()
$ended = 'Duration reached'
$nextDue = [double]$IntervalSeconds
while ($clock.Elapsed.TotalSeconds -lt $DurationSeconds) {
    $scheduled = [math]::Min($nextDue, [double]$DurationSeconds)
    $sleepSeconds = $scheduled - $clock.Elapsed.TotalSeconds
    if ($sleepSeconds -gt 0) { Start-Sleep -Milliseconds ([int][math]::Max(1,[math]::Ceiling($sleepSeconds * 1000))) }
    try {
        $targetProcess.Refresh()
        if ($targetProcess.HasExited -or $targetProcess.StartTime.ToUniversalTime() -ne $identity) { $ended = 'Process ended'; break }
        $elapsed = $clock.Elapsed.TotalSeconds
        $sampleTimeUtc = [DateTime]::UtcNow.ToString('o')
        $cpu = $targetProcess.TotalProcessorTime.TotalSeconds
        $working = $targetProcess.WorkingSet64
        $privateBytes = $targetProcess.PrivateMemorySize64
        $threads = $targetProcess.Threads.Count
        $handles = $targetProcess.HandleCount
    } catch { $ended = 'Process ended or became inaccessible'; break }
    $privateWorkingSet = $null
    $privateCounterStart = $clock.Elapsed.TotalSeconds
    try {
        $perf = @(Get-CimInstance -ClassName Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$ProcessId" -ErrorAction Stop)
        if ($perf.Count -eq 1 -and $null -ne $perf[0].WorkingSetPrivate) { $privateWorkingSet = [double]$perf[0].WorkingSetPrivate }
    } catch { }
    $privateCounterSeconds = $clock.Elapsed.TotalSeconds - $privateCounterStart
    $gpu = $null
    $gpuCounterStart = $clock.Elapsed.TotalSeconds
    if ($IncludeGpu) {
        try {
            $engines = @(Get-CimInstance -ClassName Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -ErrorAction Stop | Where-Object { $_.Name -match ("^pid_" + $ProcessId + "_") })
            if ($engines.Count -gt 0) { $gpu = [double](($engines | Measure-Object -Property UtilizationPercentage -Maximum).Maximum) }
        } catch { }
    }
    $gpuCounterSeconds = if ($IncludeGpu) { $clock.Elapsed.TotalSeconds - $gpuCounterStart } else { $null }
    $slot = Get-NextSamplingSlot $nextDue $IntervalSeconds $clock.Elapsed.TotalSeconds
    $records.Add([pscustomobject]@{
        SampleTimeUtc = $sampleTimeUtc; Mode = $(if ($Simulated) {'Simulated'} else {'PlayOnLAN'}); ProcessId = $ProcessId; LogicalProcessorCount = $logical
        ElapsedSeconds = $elapsed; CpuTimeSeconds = $cpu; CpuPercentTotalCapacity = Get-NormalizedCpuPercent ($cpu - $previousCpu) ($elapsed - $previousElapsed) $logical
        WorkingSetBytes = $working; PrivateWorkingSetBytes = $privateWorkingSet; PrivateCommittedBytes = $privateBytes
        ThreadCount = $threads; HandleCount = $handles; GpuBusiestEnginePercent = $gpu
        ScheduledSeconds = $scheduled; SamplingLatenessSeconds = [math]::Max(0, $elapsed - $scheduled); PrivateCounterSeconds = $privateCounterSeconds; GpuCounterSeconds = $gpuCounterSeconds; SkippedIntervals = $slot.SkippedIntervals
    })
    $nextDue = $slot.NextSeconds
    $previousCpu = $cpu; $previousElapsed = $elapsed
}
if ($CsvPath) {
    $exportRows = foreach ($row in $records) {
        $fields = [ordered]@{}
        foreach ($property in $row.PSObject.Properties) {
            $value = $property.Value
            if ($null -ne $value -and $value -is [IFormattable]) { $value = $value.ToString($null, [Globalization.CultureInfo]::InvariantCulture) }
            $fields[$property.Name] = $value
        }
        [pscustomobject]$fields
    }
    $exportRows | Export-Csv -LiteralPath $CsvPath -NoTypeInformation -Encoding UTF8
}
Write-Host "Mode: $(if ($Simulated) {'Simulated (not gaming)'} else {'PlayOnLAN'}); PID: $ProcessId; logical processors: $logical; elapsed: $([math]::Round($clock.Elapsed.TotalSeconds,2)) s; samples: $($records.Count); $ended"
foreach ($column in @('CpuPercentTotalCapacity','WorkingSetBytes','PrivateWorkingSetBytes','PrivateCommittedBytes','ThreadCount','HandleCount','GpuBusiestEnginePercent','SamplingLatenessSeconds','PrivateCounterSeconds','GpuCounterSeconds','SkippedIntervals')) {
    $values = @($records | ForEach-Object { if ($null -ne $_.$column) { [double]$_.$column } })
    $stats = Get-SampleStatistics $values
    if ($null -eq $stats) { Write-Host "${column}: unavailable" }
    else { Write-Host ("{0}: avg {1:N3}, median {2:N3}, p95 {3:N3}, max {4:N3} (n={5})" -f $column,$stats.Average,$stats.Median,$stats.P95,$stats.Maximum,$stats.Count) }
}
if ($CsvPath) { Write-Host "CSV: $CsvPath" }
