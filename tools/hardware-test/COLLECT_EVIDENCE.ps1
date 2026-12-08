$ErrorActionPreference = 'Stop'
$manifestPath = Join-Path $PSScriptRoot 'BUILD.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { Write-Error 'Falta BUILD.json.'; exit 1 }
$build = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$folder = Join-Path $PSScriptRoot 'evidence'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$path = Join-Path $folder ("evidence-{0}.txt" -f (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$lines = [Collections.Generic.List[string]]::new()
$lines.Add("Timestamp: $(Get-Date -Format o)")
$lines.Add("Build commit: $($build.commit)")
$lines.Add('Solo interfaces y direcciones IPv4; no se consultan perfiles, SSID, claves ni transcripciones.')
try {
    foreach ($nic in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if ($nic.NetworkInterfaceType -ne 'Wireless80211' -and $nic.Description -notmatch 'Wi-Fi Direct|WiFi Direct|Virtual.*Wi-Fi') { continue }
        $lines.Add("Interface: $($nic.Name); description: $($nic.Description); status: $($nic.OperationalStatus); id: $($nic.Id)")
        foreach ($ip in $nic.GetIPProperties().UnicastAddresses) {
            if ($ip.Address.AddressFamily -eq 'InterNetwork') { $lines.Add("  IPv4: $($ip.Address)") }
        }
    }
} catch { $lines.Add('UNKNOWN: no se pudo enumerar interfaces o IPv4. No se solicitaron permisos adicionales.') }
$lines.Add('UNKNOWN: banda, canal, seguridad, asociacion y direccion host dedicada no se infieren de esta lista.')
$lines.Add('UNKNOWN: tabla de rutas y perfiles no incluidos para limitar informacion privada. Consulte la consola y el tablet.')
$lines.Add('IMPORTANTE: una IP de esta lista no demuestra que sea la IP dedicada de PlayOnLAN.')
[IO.File]::WriteAllLines($path, $lines, [Text.UTF8Encoding]::new($false))
Write-Host "Evidencia local guardada en: $path"
Write-Host 'Revise el archivo antes de compartirlo: contiene nombres de interfaces, identificadores e IP locales.'
Write-Host 'No incluye contrasenas ni transcripcion de la aplicacion. Si un dato no esta disponible, registre Unknown.'
