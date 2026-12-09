<#
Clase 5 · Apaga y borra el enrutador, azul, verde y la red del Blue-Green local. Las imágenes se conservan.
Uso:  .\Despliegue\Apagar-BlueGreen.ps1
Elaborado por Jairo Alberto Zúñiga Gómez © 2026
#>
foreach ($c in "c5-enrutador", "c5-pagos-azul", "c5-pagos-verde") { docker rm -f $c *> $null }
docker network rm c5-red *> $null
Remove-Item (Join-Path $PSScriptRoot "enrutador/activo") -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Blue-Green apagado: no queda nada en los puertos 5004, 7004, 5014 ni 5024." -ForegroundColor Cyan
