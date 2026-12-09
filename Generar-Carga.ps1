#Requires -Version 7
# Generar-Carga.ps1 · Clase 6 · crea pedidos durante un rato para que el tablero y las alarmas tengan datos.
# Uso (PowerShell 7, en la carpeta del kit):
#     .\Generar-Carga.ps1                         → 1 pedido por segundo durante 90 s, ningún pago rechazado
#     .\Generar-Carga.ps1 -TasaRechazo 0.2        → además, Pagos rechaza el 20 % de los cobros
#     .\Generar-Carga.ps1 -TasaFalloEnvio 0.3     → el canal de notificaciones falla el 30 % de los envíos (Tarea 3)
#     .\Generar-Carga.ps1 -Segundos 60 -PorSegundo 3
# Al empezar repone a 1000 el stock de los productos 1, 2 y 3; al terminar deja Pagos sin rechazos.
param(
    [int]$Segundos = 90,
    [int]$PorSegundo = 1,
    [double]$TasaRechazo = 0,
    [double]$TasaFalloEnvio = 0,
    [string]$Gateway = "http://localhost:5000",
    [string]$Pagos = "http://localhost:5004",
    [string]$Notificaciones = "http://localhost:5003"
)

function Token($email, $clave) {
    (Invoke-RestMethod -Method Post "$Gateway/api/auth/login" -ContentType "application/json" `
        -Body (@{ email = $email; clave = $clave } | ConvertTo-Json)).token
}
$admin = @{ Authorization = "Bearer $(Token 'admin@example.com' 'Admin2026!')" }
foreach ($id in 1, 2, 3) {
    $null = Invoke-WebRequest -Method Put "$Gateway/api/v1/productos/$id/stock" -ContentType "application/json" `
        -Headers $admin -Body (@{ cantidad = 1000 } | ConvertTo-Json) -SkipHttpErrorCheck
}
$null = Invoke-RestMethod -Method Post "$Pagos/simulacion/pagos?tasaRechazo=$TasaRechazo"
$null = Invoke-RestMethod -Method Post "$Notificaciones/simulacion/fallo-envio?tasa=$TasaFalloEnvio"
Write-Host ("El canal de notificaciones falla el {0:P0} de los envíos." -f $TasaFalloEnvio)
Write-Host ("Pagos rechaza el {0:P0} de los cobros. Carga: {1} pedido(s) por segundo durante {2} s." -f $TasaRechazo, $PorSegundo, $Segundos)

$h = @{ Authorization = "Bearer $(Token 'user@example.com' 'Cliente2026!')" }
$fin = (Get-Date).AddSeconds($Segundos)
$creados = 0; $fallidos = 0
try {
    while ((Get-Date) -lt $fin) {
        $vuelta = [Diagnostics.Stopwatch]::StartNew()
        for ($k = 0; $k -lt $PorSegundo; $k++) {
            $cuerpo = @{ lineas = @(@{ productoId = (Get-Random -Minimum 1 -Maximum 4); cantidad = 1 }) } | ConvertTo-Json -Depth 3
            $r = Invoke-WebRequest -Method Post "$Gateway/api/v1/pedidos" -ContentType "application/json" `
                -Headers $h -Body $cuerpo -SkipHttpErrorCheck
            if ($r.StatusCode -eq 202) { $creados++ } else { $fallidos++ }
        }
        Write-Host -NoNewline ("`rCreados: {0} · rechazados por el gateway: {1} · quedan {2,3} s " -f $creados, $fallidos, [int]($fin - (Get-Date)).TotalSeconds)
        $resto = 1000 - $vuelta.ElapsedMilliseconds
        if ($resto -gt 0) { Start-Sleep -Milliseconds $resto }
    }
}
finally {
    $null = Invoke-RestMethod -Method Post "$Pagos/simulacion/pagos?tasaRechazo=0"
    $null = Invoke-RestMethod -Method Post "$Notificaciones/simulacion/fallo-envio?tasa=0"
    Write-Host ""
    Write-Host "Listo. Pagos y el canal de notificaciones vuelven a 0 % de fallas. Mire el tablero: http://localhost:5000/tablero"
}
