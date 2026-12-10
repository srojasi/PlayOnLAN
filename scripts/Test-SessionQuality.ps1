[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$SessionLocalAddress,
    [Parameter(Mandatory=$true)][string]$SessionPeerAddress,
    [Parameter(Mandatory=$true)][switch]$ConfirmSessionPeer,
    [ValidateRange(1,60)][int]$Count = 10,
    [ValidateRange(2,60)][int]$IntervalSeconds = 2,
    [ValidateRange(100,1000)][int]$TimeoutMilliseconds = 1000,
    [string]$CsvPath
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/MeasurementMath.ps1"
. "$PSScriptRoot/NetworkQualitySafety.ps1"
if (-not $ConfirmSessionPeer) { throw 'Confirm that both addresses were read from the current PlayOnLAN session.' }
$local = $null; $peer = $null
if (-not [Net.IPAddress]::TryParse($SessionLocalAddress, [ref]$local) -or -not [Net.IPAddress]::TryParse($SessionPeerAddress, [ref]$peer) -or $local.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or $peer.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) { throw 'An IPv4 local address and IPv4 peer address are required.' }
if (-not (Test-PrivateIPv4 $local) -or -not (Test-PrivateIPv4 $peer) -or $local.Equals($peer)) { throw 'Addresses must be distinct private or link-local IPv4 addresses.' }
$matches = @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | ForEach-Object { $nic=$_; $nic.GetIPProperties().UnicastAddresses | Where-Object { $_.Address.Equals($local) } | ForEach-Object { [pscustomobject]@{ Interface=$nic; Address=$_ } } })
if ($matches.Count -ne 1) { throw 'The local address does not match exactly one interface.' }
$mask = $matches[0].Address.IPv4Mask
if (-not (Test-LocalSubnetPeer $local $peer $mask)) { throw 'The peer must be a usable address on the selected local subnet.' }
$lb=$local.GetAddressBytes(); $pb=$peer.GetAddressBytes()
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class PlayOnLanIcmp {
 [DllImport("iphlpapi.dll", SetLastError=true)] static extern IntPtr IcmpCreateFile();
 [DllImport("iphlpapi.dll", SetLastError=true)] static extern bool IcmpCloseHandle(IntPtr handle);
 [DllImport("iphlpapi.dll", SetLastError=true)] static extern uint IcmpSendEcho2Ex(IntPtr h, IntPtr e, IntPtr apc, IntPtr context, uint src, uint dst, byte[] data, ushort length, IntPtr options, IntPtr reply, uint size, uint timeout);
 public static IntPtr Open() { var h=IcmpCreateFile(); if(h==new IntPtr(-1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()); return h; }
 public static void Close(IntPtr h) { IcmpCloseHandle(h); }
 public static long[] Probe(IntPtr h, byte[] source, byte[] destination, uint timeout) {
  var buffer=Marshal.AllocHGlobal(512);
  try { var data=new byte[16]; uint n=IcmpSendEcho2Ex(h,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,BitConverter.ToUInt32(source,0),BitConverter.ToUInt32(destination,0),data,(ushort)data.Length,IntPtr.Zero,buffer,512,timeout);
   if(n==0) { int error=Marshal.GetLastWin32Error(); return new long[]{error==0 ? -1 : error,-1}; }
   return new long[]{(uint)Marshal.ReadInt32(buffer,4),(uint)Marshal.ReadInt32(buffer,8)};
  } finally { Marshal.FreeHGlobal(buffer); }
 }
}
"@
$handle=[PlayOnLanIcmp]::Open(); $rows=[Collections.Generic.List[object]]::new(); $rtts=[Collections.Generic.List[double]]::new(); $intervalClock=[Diagnostics.Stopwatch]::StartNew()
try {
    for ($i=0;$i -lt $Count;$i++) {
        if ($i -gt 0) { $wait=($i*$IntervalSeconds)-$intervalClock.Elapsed.TotalSeconds; if ($wait -gt 0) { Start-Sleep -Milliseconds ([int]($wait*1000)) } }
        $result=[PlayOnLanIcmp]::Probe($handle,$lb,$pb,[uint32]$TimeoutMilliseconds)
        $status=if ($result[0] -eq 0) { 'Reply' } elseif ($result[0] -eq 11010) { 'Timeout' } else { 'Error' }
        $rtt=if ($status -eq 'Reply') { [double]$result[1] } else { $null }
        if ($null -ne $rtt) { $rtts.Add($rtt) }
        $rows.Add([pscustomobject]@{ Probe=$i+1; TimestampUtc=[DateTime]::UtcNow.ToString('o'); Status=$status; StatusCode=$result[0]; RoundTripMs=$rtt })
    }
} finally { [PlayOnLanIcmp]::Close($handle) }
if ($CsvPath) { $rows | Export-Csv -LiteralPath $CsvPath -NoTypeInformation -Encoding UTF8 }
$timeouts=@($rows | Where-Object Status -eq 'Timeout').Count; $errors=@($rows | Where-Object Status -eq 'Error').Count
$timeoutsOnlyStreak=0; $maximumTimeoutStreak=0
foreach ($row in $rows) { if ($row.Status -eq 'Timeout') { $timeoutsOnlyStreak++; $maximumTimeoutStreak=[math]::Max($maximumTimeoutStreak,$timeoutsOnlyStreak) } else { $timeoutsOnlyStreak=0 } }
$answeredOrTimeout=$rtts.Count+$timeouts
$probeLoss=if ($answeredOrTimeout -gt 0) { 100.0*$timeouts/$answeredOrTimeout } else { $null }
Write-Host "Probes: $($rows.Count); replies: $($rtts.Count); timeouts: $timeouts; errors: $errors; longest consecutive timeout streak: $maximumTimeoutStreak."
if ($null -ne $probeLoss) { Write-Host ("Timeout fraction among replies and timeouts: {0:N2}% (errors excluded)" -f $probeLoss) }
Write-Host 'Timeouts are not video loss and ICMP may be blocked.'
$stats=Get-SampleStatistics @($rtts)
if ($null -ne $stats) { Write-Host ("RTT ms: avg {0:N2}, median {1:N2}, p95 {2:N2}, max {3:N2}" -f $stats.Average,$stats.Median,$stats.P95,$stats.Maximum) }
if ($rtts.Count -gt 1) { $differences=for($i=1;$i -lt $rtts.Count;$i++){ [math]::Abs($rtts[$i]-$rtts[$i-1]) }; Write-Host ("Mean absolute difference between successive successful RTTs (ms): {0:N2}" -f (($differences | Measure-Object -Average).Average)) }
Write-Host 'RTT is not one-way or input-to-display latency; consecutive timeouts alone do not prove a connection interruption.'
