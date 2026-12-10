function Get-NormalizedCpuPercent {
    param([double]$CpuSeconds, [double]$ElapsedSeconds, [int]$LogicalProcessors)
    if ($ElapsedSeconds -le 0 -or $CpuSeconds -lt 0 -or $LogicalProcessors -le 0) { return $null }
    return 100.0 * $CpuSeconds / ($ElapsedSeconds * $LogicalProcessors)
}
function Get-SampleStatistics {
    param([double[]]$Values)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $count = $sorted.Count
    $median = if (($count % 2) -eq 1) { $sorted[[int][math]::Floor($count / 2)] } else { ($sorted[$count / 2 - 1] + $sorted[$count / 2]) / 2.0 }
    [pscustomobject]@{ Count = $count; Average = (($sorted | Measure-Object -Average).Average); Median = $median; P95 = $sorted[[math]::Ceiling($count * 0.95) - 1]; Maximum = $sorted[-1] }
}

function Get-NextSamplingSlot {
    param([double]$PreviousScheduledSeconds, [double]$IntervalSeconds, [double]$CollectionFinishedSeconds)
    if ($IntervalSeconds -le 0) { throw 'Interval must be positive.' }
    $next = $PreviousScheduledSeconds + $IntervalSeconds
    $skipped = if ($next -le $CollectionFinishedSeconds) { [int][math]::Floor(($CollectionFinishedSeconds - $next) / $IntervalSeconds) + 1 } else { 0 }
    [pscustomobject]@{ NextSeconds = $next + $skipped * $IntervalSeconds; SkippedIntervals = $skipped }
}
