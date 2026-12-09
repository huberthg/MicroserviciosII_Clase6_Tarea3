<#
Clase 5 · Rollback manual: devuelve el tráfico a la otra copia (azul ↔ verde), si sigue encendida y sana.
Es instantáneo porque la versión anterior nunca se apagó: solo cambia a quién apunta el enrutador.
Uso:  .\Despliegue\Revertir.ps1
Elaborado por Jairo Alberto Zúñiga Gómez © 2026
#>
$ErrorActionPreference = "Stop"
$archivo = Join-Path $PSScriptRoot "enrutador/activo/activo.conf"
if (-not (Test-Path $archivo)) { Write-Host "No hay despliegue: ejecute primero Desplegar-BlueGreen.ps1" -ForegroundColor Red; exit 1 }
if ((Get-Content $archivo -TotalCount 1) -notmatch "activo: (azul|verde)") { Write-Host "activo.conf no tiene el formato esperado" -ForegroundColor Red; exit 1 }
$actual = $Matches[1]
$otro = if ($actual -eq "azul") { "verde" } else { "azul" }
$puerto = if ($otro -eq "azul") { 5014 } else { 5024 }

# Solo se vuelve a una copia sana: /health debe responder 200.
try { $salud = (Invoke-WebRequest "http://localhost:$puerto/health" -TimeoutSec 2 -SkipHttpErrorCheck).StatusCode } catch { $salud = 0 }
if ($salud -ne 200) { Write-Host "$otro no está sano (puerto ${puerto}, /health = $salud): no se revierte" -ForegroundColor Red; exit 1 }
$v = (Invoke-RestMethod "http://localhost:$puerto/version" -TimeoutSec 2).version

$hora = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
@("# activo: $otro · versión $v · $hora",
  "upstream pagos_http { server c5-pagos-${otro}:5004; }",
  "upstream pagos_grpc { server c5-pagos-${otro}:7004; }") | Set-Content -Path $archivo -Encoding utf8NoBOM
docker exec c5-enrutador nginx -s reload 2>&1 | Out-Null
Start-Sleep -Milliseconds 800          # nginx arranca sus procesos nuevos en segundo plano
Write-Host "ROLLBACK MANUAL: el tráfico pasa de $actual a $otro ($v)" -ForegroundColor Yellow
