<#
Clase 5 · Tráfico continuo hacia Pagos, por el enrutador, mientras se despliega en otra terminal.
Hace una solicitud a /version cada 100 ms, avisa cada vez que cambia la versión que responde
y al final cuenta cuántas fallaron. Un Blue-Green bien hecho termina con «fallidas: 0».
Uso:  .\Despliegue\Probar-Trafico.ps1               (30 segundos)
      .\Despliegue\Probar-Trafico.ps1 -Segundos 60
Elaborado por Jairo Alberto Zúñiga Gómez © 2026
#>
param([int] $Segundos = 30)
$total = 0; $fallidas = 0; $anterior = ""; $conteo = [ordered]@{}
$reloj = [Diagnostics.Stopwatch]::StartNew()
Write-Host "Tráfico hacia http://localhost:5004/version durante $Segundos s (Ctrl+C para cortar)" -ForegroundColor Cyan
while ($reloj.Elapsed.TotalSeconds -lt $Segundos) {
    $total++
    try {
        $r = Invoke-WebRequest "http://localhost:5004/version" -TimeoutSec 2 -SkipHttpErrorCheck
        if ($r.StatusCode -ne 200) { throw "HTTP $($r.StatusCode)" }
        $j = $r.Content | ConvertFrom-Json
        $clave = "$($j.color) $($j.version)"
        $conteo[$clave] = 1 + ($conteo[$clave] ?? 0)
        if ($clave -ne $anterior) {
            Write-Host ("{0,6:N1} s · #{1,-4} responde {2}" -f $reloj.Elapsed.TotalSeconds, $total, $clave) -ForegroundColor Green
            $anterior = $clave
        }
    } catch {
        $fallidas++
        Write-Host ("{0,6:N1} s · #{1,-4} FALLÓ: {2}" -f $reloj.Elapsed.TotalSeconds, $total, $_.Exception.Message) -ForegroundColor Red
    }
    Start-Sleep -Milliseconds 100
}
$detalle = ($conteo.Keys | ForEach-Object { "${_}: $($conteo[$_])" }) -join " · "
$color = if ($fallidas -eq 0) { "Green" } else { "Red" }
Write-Host "Solicitudes: $total · fallidas: $fallidas · $detalle" -ForegroundColor $color
