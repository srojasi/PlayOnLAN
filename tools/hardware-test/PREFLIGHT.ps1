$ErrorActionPreference = 'Stop'
function Report([string]$State, [string]$Message) { Write-Host "[$State] $Message" }
$manifestPath = Join-Path $PSScriptRoot 'BUILD.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { Report 'FAIL' 'Falta BUILD.json. No inicie la prueba.'; exit 1 }
$build = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$failed = $false
foreach ($file in $build.files) {
    if (-not (Test-Path -LiteralPath $file.path -PathType Leaf)) { Report 'FAIL' "Falta archivo: $($file.path)"; $failed = $true; continue }
    $hash = (Get-FileHash -LiteralPath $file.path -Algorithm SHA256).Hash
    if ($hash -eq $file.sha256) { Report 'PASS' "Integridad: $([IO.Path]::GetFileName($file.path))" }
    else { Report 'FAIL' "Archivo cambiado: $($file.path). No inicie."; $failed = $true }
}
foreach ($name in @('START_HERE.html','RECOVERY.html','START_TEST.ps1','COLLECT_EVIDENCE.ps1','RESULTS.md')) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot $name) -PathType Leaf) { Report 'PASS' "Disponible: $name" }
    else { Report 'FAIL' "Falta $name"; $failed = $true }
}
Report 'PASS' "Commit de compilacion esperado: $($build.commit)"
try {
    $runtimes = @(& dotnet --list-runtimes 2>$null)
    if ($LASTEXITCODE -eq 0 -and ($runtimes -match '^Microsoft\.NETCore\.App 10\.0\.')) { Report 'PASS' 'Runtime Microsoft.NETCore.App 10.0 disponible.' }
    else { Report 'FAIL' 'No se encontro runtime .NET 10 x64; no inicie.'; $failed = $true }
} catch { Report 'FAIL' 'No se pudo consultar dotnet.'; $failed = $true }
try {
    $env:GIT_OPTIONAL_LOCKS = '0'
    $head = (& git -C $build.repo rev-parse HEAD 2>$null)
    & git -C $build.repo merge-base --is-ancestor $build.commit HEAD 2>$null
    if ($LASTEXITCODE -eq 0) { Report 'PASS' "El commit probado pertenece al historial actual (HEAD $head)." }
    else { Report 'WARNING' 'No se pudo confirmar el commit en el historial actual.' }
    & git -c core.excludesFile= -C $build.repo diff --quiet $build.commit -- src/PlayOnLAN.Poc 2>$null
    if ($LASTEXITCODE -eq 0) { Report 'PASS' 'El codigo de la aplicacion coincide con el commit probado.' }
    elseif ($LASTEXITCODE -eq 1) { Report 'FAIL' 'El codigo de la aplicacion difiere del commit probado.'; $failed = $true }
    else { Report 'UNKNOWN' 'No se pudo verificar el codigo fuente contra el commit.' }
    $state = @(& git -c core.excludesFile= -C $build.repo status --porcelain 2>$null)
    if ($LASTEXITCODE -ne 0) { Report 'UNKNOWN' 'No se pudo consultar el estado de Git.' }
    elseif ($state.Count -eq 0) { Report 'PASS' 'Arbol Git limpio.' }
    else { Report 'WARNING' 'Hay cambios en el repositorio; consulte git status antes de probar.' }
} catch { Report 'UNKNOWN' 'Git no esta disponible; la integridad binaria sigue comprobada por hash.' }
try {
    $adapters = @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces())
    $realtek = @($adapters | Where-Object { $_.Description -match 'Realtek 8852CE' -and $_.NetworkInterfaceType -eq 'Wireless80211' })
    if ($realtek.Count -gt 0) { Report 'PASS' "Adaptador Realtek detectado; estado: $($realtek[0].OperationalStatus)." }
    else { Report 'UNKNOWN' 'No se detecto Realtek 8852CE mediante la enumeracion disponible.' }
    $asus = @($adapters | Where-Object { $_.Description -match 'USB-AC53|AC53 Nano' -and $_.OperationalStatus -ne 'NotPresent' })
    if ($asus.Count -gt 0) { Report 'WARNING' 'Posible adaptador ASUS detectado. Compruebe fisicamente su desconexion.' }
    else { Report 'UNKNOWN' 'ASUS no detectado por nombre; verifique fisicamente que este desconectado.' }
    $wifi = @($adapters | Where-Object { $_.NetworkInterfaceType -eq 'Wireless80211' -and $_.OperationalStatus -eq 'Up' })
    if ($wifi.Count -gt 0) { Report 'PASS' 'Hay una interfaz Wi-Fi activa; esto no confirma acceso a Internet.' }
    else { Report 'WARNING' 'No se encontro una interfaz Wi-Fi activa.' }
    foreach ($nic in $realtek) {
        $v4 = @($nic.GetIPProperties().UnicastAddresses | Where-Object { $_.Address.AddressFamily -eq 'InterNetwork' } | ForEach-Object { $_.Address.ToString() })
        if ($v4.Count -gt 0) { Report 'PASS' "IPv4 de la interfaz Realtek actual: $($v4 -join ', ')" }
        else { Report 'UNKNOWN' 'La interfaz Realtek no informa IPv4; no implica que el AP funcione o falle.' }
    }
} catch { Report 'UNKNOWN' 'Enumeracion de interfaces no disponible sin permisos adicionales.' }
try {
    $interfaceInfo = @(& netsh wlan show interfaces 2>$null)
    $connectionState = @($interfaceInfo | Where-Object { $_ -match '^\s*State\s*:\s*(connected|disconnected)\s*$' } | Select-Object -First 1)
    if ($connectionState.Count -gt 0) { Report 'PASS' "Estado Wi-Fi informado: $($connectionState[0].Trim())" }
    else { Report 'UNKNOWN' 'Windows no informo el estado de asociacion Wi-Fi; verifique manualmente en Configuracion.' }
} catch { Report 'UNKNOWN' 'La consulta de asociacion Wi-Fi fue denegada o no esta disponible; verifique manualmente.' }
try {
    $caps = @(& netsh wlan show wirelesscapabilities 2>$null)
    $go = @($caps | Where-Object { $_ -match 'Wi-Fi Direct GO\s*:' } | Select-Object -First 1)
    if ($go.Count -gt 0 -and $go[0] -match ':\s*Supported\s*$') { Report 'PASS' "Capacidad informada por controlador: $($go[0].Trim())" }
    elseif ($go.Count -gt 0) { Report 'WARNING' "Capacidad informada por controlador: $($go[0].Trim())" }
    else { Report 'UNKNOWN' 'La capacidad Wi-Fi Direct GO no pudo determinarse; no se asume que falte.' }
} catch { Report 'UNKNOWN' 'netsh no pudo informar capacidades.' }
Report 'MANUAL CHECK REQUIRED' 'Confirme zona con cobertura movil desactivada en Configuracion > Red e Internet > Zona con cobertura movil.'
Report 'MANUAL CHECK REQUIRED' 'Confirme la desconexion fisica del ASUS y anote el perfil Wi-Fi actual sin revelar su contrasena.'
Report 'UNKNOWN' 'Estado de zona movil y seleccion efectiva del adaptador no se determinan automaticamente.'
if ($failed) { Report 'FAIL' 'Preflight incompleto. No inicie hasta corregir los fallos.'; exit 1 }
Report 'PASS' 'Comprobaciones automaticas terminadas. Complete las comprobaciones manuales.'
