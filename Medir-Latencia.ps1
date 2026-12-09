#Requires -Version 7
# Medir-Latencia.ps1 · Clase 6 · ¿cuánto tarda validar un pedido de 5 líneas? Mide P50, P95 y P99.
# Envía N validaciones (POST /api/v1/pedidos/validar: no crea pedidos ni gasta stock), mide cada una desde el
# cliente y muestra los percentiles y un histograma. Uso (PowerShell 7, en la carpeta del kit):
#     .\Medir-Latencia.ps1               → 100 solicitudes
#     .\Medir-Latencia.ps1 -Veces 200
param(
    [int]$Veces = 100,
    [string]$Gateway = "http://localhost:5000"
)

$login = Invoke-RestMethod -Method Post "$Gateway/api/auth/login" -ContentType "application/json" `
    -Body (@{ email = "user@example.com"; clave = "Cliente2026!" } | ConvertTo-Json)
$h = @{ Authorization = "Bearer $($login.token)" }
# Un pedido de 5 líneas: Pedidos consulta a Productos una vez por línea.
$cuerpo = @{ lineas = @(1, 2, 3, 1, 2 | ForEach-Object { @{ productoId = $_; cantidad = 1 } }) } | ConvertTo-Json -Depth 3

# Calentamiento: la primera llamada abre las conexiones y no se cuenta.
$null = Invoke-WebRequest -Method Post "$Gateway/api/v1/pedidos/validar" -ContentType "application/json" -Headers $h -Body $cuerpo -SkipHttpErrorCheck

$ms = [System.Collections.Generic.List[double]]::new()
$errores = 0
for ($i = 1; $i -le $Veces; $i++) {
    $reloj = [Diagnostics.Stopwatch]::StartNew()
    $r = Invoke-WebRequest -Method Post "$Gateway/api/v1/pedidos/validar" -ContentType "application/json" `
        -Headers $h -Body $cuerpo -SkipHttpErrorCheck
    $reloj.Stop()
    if ($r.StatusCode -ne 200) { $errores++ }
    $ms.Add($reloj.Elapsed.TotalMilliseconds)
    if ($i % 20 -eq 0) { Write-Host -NoNewline "." }
}
Write-Host ""

$orden = $ms | Sort-Object
function Percentil([int]$p) { $orden[[Math]::Max(0, [Math]::Ceiling($p / 100 * $orden.Count) - 1)] }
$p50 = Percentil 50; $p95 = Percentil 95; $p99 = Percentil 99
$prom = ($ms | Measure-Object -Average).Average

Write-Host ("Solicitudes: {0} · errores: {1}" -f $Veces, $errores)
Write-Host ("Promedio: {0,6:N0} ms" -f $prom)
Write-Host ("P50:      {0,6:N0} ms   (la mitad tarda menos que esto)" -f $p50) -ForegroundColor Green
Write-Host ("P95:      {0,6:N0} ms" -f $p95) -ForegroundColor Yellow
Write-Host ("P99:      {0,6:N0} ms   (lo que sufre 1 de cada 100 clientes)" -f $p99) -ForegroundColor Red
Write-Host ("Máximo:   {0,6:N0} ms" -f $orden[-1])
Write-Host ""
Write-Host "Histograma (cada # = 1 solicitud):"
$tramos = @(100, 200, 300, 400, 500, 700, 1000, [double]::MaxValue)
$desde = 0
foreach ($hasta in $tramos) {
    $n = @($ms | Where-Object { $_ -ge $desde -and $_ -lt $hasta }).Count
    $etq = if ($hasta -eq [double]::MaxValue) { "{0,5}+    ms" -f $desde } else { "{0,5}-{1,-4} ms" -f $desde, $hasta }
    if ($n -gt 0) { Write-Host ("  {0} {1,3} {2}" -f $etq, $n, ('#' * [Math]::Min($n, 60))) }
    $desde = $hasta
}
