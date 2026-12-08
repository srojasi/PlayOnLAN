$ErrorActionPreference = 'Stop'
$manifest = Join-Path $PSScriptRoot 'BUILD.json'
if (-not (Test-Path -LiteralPath $manifest -PathType Leaf)) { Write-Error 'Falta BUILD.json; no se inicio nada.'; exit 1 }
$build = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
if (@($build.files | Where-Object { $_.path -eq $build.exe }).Count -ne 1) { Write-Error 'El ejecutable no esta cubierto por BUILD.json; no se inicio nada.'; exit 1 }
foreach ($file in $build.files) {
    if (-not (Test-Path -LiteralPath $file.path -PathType Leaf) -or (Get-FileHash -LiteralPath $file.path -Algorithm SHA256).Hash -ne $file.sha256) {
        Write-Error 'Falta un archivo de ejecucion o su hash cambio; no se inicio nada.'; exit 1
    }
}
if ([Console]::IsInputRedirected -or [Console]::IsOutputRedirected) { Write-Error 'Se requiere una consola interactiva; no se inicio nada.'; exit 1 }
Write-Host "Commit probado: $($build.commit)"
Write-Host "Ejecutable: $($build.exe)"
Write-Host 'Esto puede interrumpir la conexion Wi-Fi. NO desconecta la red ni cambia adaptadores automaticamente.'
Write-Host 'Compruebe que Mobile Hotspot esta apagado, que ASUS esta desconectado y que ya desconecto la Wi-Fi externa.'
Write-Host 'No grabe la consola ni active una transcripcion. Escriba INICIAR para continuar.'
$answer = Read-Host 'Confirmacion'
if ($answer -cne 'INICIAR') { Write-Host 'Cancelado. No se inicio el punto de acceso.'; exit 1 }
& $build.exe start
$result = $LASTEXITCODE
Write-Host "Codigo de salida de PlayOnLAN: $result"
if ($result -ne 0) { Write-Warning 'La limpieza puede ser incierta. Abra RECOVERY.html y no repita la prueba.' }
else { Write-Host 'Compruebe el mensaje de cierre y restaure la Wi-Fi segun RECOVERY.html.' }
exit $result
