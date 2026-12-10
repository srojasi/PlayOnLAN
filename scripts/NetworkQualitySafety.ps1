function Test-PrivateIPv4([Net.IPAddress]$Address) {
    if ($null -eq $Address -or $Address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) { return $false }
    $b = $Address.GetAddressBytes()
    return ($b[0] -eq 10 -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or ($b[0] -eq 192 -and $b[1] -eq 168) -or ($b[0] -eq 169 -and $b[1] -eq 254))
}
function Test-LocalSubnetPeer([Net.IPAddress]$Local, [Net.IPAddress]$Peer, [Net.IPAddress]$Mask) {
    if (-not (Test-PrivateIPv4 $Local) -or -not (Test-PrivateIPv4 $Peer) -or $Local.Equals($Peer) -or $null -eq $Mask -or $Mask.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) { return $false }
    $maskBytes=$Mask.GetAddressBytes(); $localBytes=$Local.GetAddressBytes(); $peerBytes=$Peer.GetAddressBytes()
    $bits=($maskBytes | ForEach-Object { [Convert]::ToString($_,2).PadLeft(8,'0') }) -join ''
    if ($bits -notmatch '^1{8,30}0+$') { return $false }
    for ($i=0;$i -lt 4;$i++) { if (($localBytes[$i] -band $maskBytes[$i]) -ne ($peerBytes[$i] -band $maskBytes[$i])) { return $false } }
    $hostBytes = for ($i=0;$i -lt 4;$i++) { $peerBytes[$i] -band (255 -bxor $maskBytes[$i]) }
    if ((@($hostBytes | Where-Object { $_ -ne 0 }).Count -eq 0) -or (@(0..3 | Where-Object { $hostBytes[$_] -ne (255 -bxor $maskBytes[$_]) }).Count -eq 0)) { return $false }
    return $true
}
