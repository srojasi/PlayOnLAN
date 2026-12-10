[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
try {
    # Properties describe each adapter, not its relation to any Wi-Fi Direct group.
    $adapters = @(Get-CimInstance -Namespace root/StandardCimv2 -ClassName MSFT_NetAdapter -ErrorAction Stop |
        Where-Object { $_.HardwareInterface -eq $true -and $_.NdisPhysicalMedium -in @(1,9) })
    if ($adapters.Count -eq 0) {
        [pscustomobject]@{ State='Unavailable'; Source='MSFT_NetAdapter'; ObservedUtc=[DateTime]::UtcNow.ToString('o'); Note='No physical wireless candidates returned; this does not prove none exist.' }
    }
    foreach ($adapter in $adapters) {
        [pscustomobject]@{ State='Observed'; Source='MSFT_NetAdapter'; ObservedUtc=[DateTime]::UtcNow.ToString('o'); Name=$adapter.Name; Description=$adapter.InterfaceDescription; InterfaceGuid=$adapter.InterfaceGuid; DriverVersion=$(if ($adapter.DriverVersionString) {$adapter.DriverVersionString} else {'Unavailable'}); TransmitLinkMbps=$(if ($adapter.TransmitLinkSpeed -gt 0) {[math]::Round($adapter.TransmitLinkSpeed / 1000000.0,2)} else {'Unavailable'}); ReceiveLinkMbps=$(if ($adapter.ReceiveLinkSpeed -gt 0) {[math]::Round($adapter.ReceiveLinkSpeed / 1000000.0,2)} else {'Unavailable'}); Note='Physical interface reports only; neither GO attribution nor actual throughput is established.' }
    }
} catch {
    $state = if ($_.Exception.HResult -in @(-2147024891,-2147217405) -or $_.Exception -is [UnauthorizedAccessException] -or $_.CategoryInfo.Category -eq 'PermissionDenied' -or $_.Exception.StatusCode -eq 'AccessDenied') { 'AccessDenied' } else { 'Unknown' }
    [pscustomobject]@{ State=$state; Source='MSFT_NetAdapter'; ObservedUtc=[DateTime]::UtcNow.ToString('o'); Note='Read-only inventory unavailable; no settings were changed.' }
}
