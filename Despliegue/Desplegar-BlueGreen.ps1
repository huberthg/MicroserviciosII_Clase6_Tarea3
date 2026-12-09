<#
Clase 5 · Despliegue Blue-Green de Pagos, con smoke tests y rollback automático por métricas.

  Hay dos copias de Pagos: azul y verde. El enrutador (nginx) manda TODO el tráfico a una sola, la «activa».
  La versión nueva se despliega en la copia inactiva, se prueba ahí sin que ningún cliente la vea,
  y solo entonces se cambia el tráfico. Si las métricas empeoran, el tráfico vuelve a la copia anterior.

  Pasos:  1 arranca la inactiva · 2 espera su salud · 3 smoke test directo · 4 cambia el tráfico
          5 smoke test por el enrutador · 6 métricas → OK, o ROLLBACK automático

Uso (PowerShell 7, en la carpeta del repositorio):
  .\Despliegue\Desplegar-BlueGreen.ps1 -Imagen ecommerce-grpc/pagos:v1                     # primer despliegue
  .\Despliegue\Desplegar-BlueGreen.ps1 -Imagen ecommerce-grpc/pagos:v2                     # azul → verde
  .\Despliegue\Desplegar-BlueGreen.ps1 -Imagen ecommerce-grpc/pagos:v3 -TasaFallas 0.4     # versión defectuosa
  .\Despliegue\Desplegar-BlueGreen.ps1 -Imagen ecommerce-grpc/pagos:v3 -SaludRota          # no arranca sana

Termina con código 0 si el despliegue queda activo, y 1 si no se cambió el tráfico o hubo rollback
(así el pipeline queda en rojo y dispara la alerta).
Elaborado por Jairo Alberto Zúñiga Gómez © 2026
#>
param(
    [Parameter(Mandatory)] [string] $Imagen,
    [string] $Version = "",
    [double] $TasaFallas = 0,            # defecto simulado: proporción de solicitudes que fallan (0 a 1)
    [switch] $SaludRota,                 # defecto simulado: /health responde 503
    [int]    $Solicitudes = 40,          # tamaño de la ventana de métricas
    [double] $UmbralErrores = 0.05       # más de 5 % de errores → rollback
)
$ErrorActionPreference = "Stop"
$aqui = $PSScriptRoot
$dirActivo = Join-Path $aqui "enrutador/activo"
$archivoActivo = Join-Path $dirActivo "activo.conf"
$red = "c5-red"
$puertoDirecto = @{ azul = 5014; verde = 5024 }
if (-not $Version) { $Version = ($Imagen -split ":")[-1] }

function Escribir($texto, $color = "Gray") { Write-Host $texto -ForegroundColor $color }

function ColorActivo {
    if (-not (Test-Path $archivoActivo)) { return $null }
    $linea = Get-Content $archivoActivo -TotalCount 1
    if ($linea -match "activo: (azul|verde) · versión (\S+)") { return @{ color = $Matches[1]; version = $Matches[2] } }
    return $null
}

function EscribirActivo($color, $version) {
    New-Item -ItemType Directory -Force $dirActivo | Out-Null
    $hora = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
    @(
        "# activo: $color · versión $version · $hora",
        "upstream pagos_http { server c5-pagos-${color}:5004; }",
        "upstream pagos_grpc { server c5-pagos-${color}:7004; }"
    ) | Set-Content -Path $archivoActivo -Encoding utf8NoBOM
}

function Existe($nombre) { [bool](docker ps -a --filter "name=^${nombre}$" --format "{{.Names}}") }

function EsperarSalud($puerto, $segundos = 20) {
    $reloj = [Diagnostics.Stopwatch]::StartNew()
    while ($reloj.Elapsed.TotalSeconds -lt $segundos) {
        try {
            $r = Invoke-WebRequest "http://localhost:$puerto/health" -TimeoutSec 2 -SkipHttpErrorCheck
            if ($r.StatusCode -eq 200) { return [int]$reloj.Elapsed.TotalSeconds }
        } catch { }
        Start-Sleep -Milliseconds 500
    }
    return -1
}

function VersionEn($puerto) {
    for ($i = 0; $i -lt 5; $i++) {          # /version puede fallar si la versión tiene TasaFallas: hasta 5 intentos
        try { return (Invoke-RestMethod "http://localhost:$puerto/version" -TimeoutSec 2).version } catch { }
    }
    return $null
}

function CambiarTrafico($color, $version) {
    EscribirActivo $color $version
    docker exec c5-enrutador nginx -s reload 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "nginx no aceptó la configuración nueva" }
    Start-Sleep -Milliseconds 800          # nginx arranca sus procesos nuevos en segundo plano
}

# --- Red y enrutador --------------------------------------------------------------------------------
docker network inspect $red *> $null
if ($LASTEXITCODE -ne 0) { docker network create $red | Out-Null }

$activo = ColorActivo
if ($activo -and -not (Existe "c5-pagos-$($activo.color)")) { $activo = $null }   # quedó un activo.conf viejo
$destino = if ($activo -and $activo.color -eq "azul") { "verde" } elseif ($activo) { "azul" } else { "azul" }

Escribir "== Despliegue Blue-Green de Pagos ==" Cyan
if ($activo) { Escribir "Activo ahora: $($activo.color) ($($activo.version)) · la versión $Version se despliega en: $destino" }
else { Escribir "No hay nada desplegado: primer despliegue en azul" }

# --- 1. Arranca la copia inactiva con la versión nueva ---------------------------------------------
Escribir "[1/6] Arranca $destino con $Imagen"
foreach ($i in $Imagen, "nginx:1.27-alpine") {      # descargar sin la barra de progreso
    docker image inspect $i *> $null
    if ($LASTEXITCODE -ne 0) { docker pull -q $i *> $null }
}
if (Existe "c5-pagos-$destino") { docker rm -f "c5-pagos-$destino" | Out-Null }
$envs = @("-e", "APP_VERSION=$Version", "-e", "APP_COLOR=$destino",
          "-e", "Simulacion__TasaFallas=$($TasaFallas.ToString([Globalization.CultureInfo]::InvariantCulture))")
if ($SaludRota) { $envs += @("-e", "Simulacion__SaludRota=true") }
docker run -d --name "c5-pagos-$destino" --network $red -p "$($puertoDirecto[$destino]):5004" @envs $Imagen | Out-Null
if ($LASTEXITCODE -ne 0) { Escribir "No se pudo arrancar ${destino}: ¿existe la imagen $Imagen?" Red; exit 1 }

# --- 2. Salud ---------------------------------------------------------------------------------------
$s = EsperarSalud $puertoDirecto[$destino]
if ($s -lt 0) {
    Escribir "[2/6] Salud de ${destino}: /health no responde 200 en 20 s" Red
    if ($activo) { Escribir "RESULTADO: NO SE CAMBIÓ EL TRÁFICO · activo = $($activo.color) ($($activo.version)) · los clientes no vieron la versión $Version" Red }
    else { Escribir "RESULTADO: PRIMER DESPLIEGUE FALLIDO · no hay versión activa" Red }
    exit 1
}
Escribir "[2/6] Salud de ${destino}: /health = 200 en $s s" Green

# --- 3. Smoke test directo, antes de que lo vea ningún cliente -------------------------------------
$v = VersionEn $puertoDirecto[$destino]
if ($v -ne $Version) {
    Escribir "[3/6] Smoke test sobre $destino (puerto $($puertoDirecto[$destino])): /version = '$v', se esperaba '$Version'" Red
    Escribir "RESULTADO: NO SE CAMBIÓ EL TRÁFICO" Red
    exit 1
}
Escribir "[3/6] Smoke test sobre $destino (puerto $($puertoDirecto[$destino])): /version = $v" Green

# --- 4. Cambio del tráfico ------------------------------------------------------------------------
if (-not (Existe "c5-enrutador")) {
    EscribirActivo $destino $Version
    $conf = Join-Path $aqui "enrutador/nginx.conf"
    docker run -d --name c5-enrutador --network $red -p 5004:5004 -p 7004:7004 `
        -v "${conf}:/etc/nginx/nginx.conf:ro" -v "${dirActivo}:/etc/nginx/activo:ro" nginx:1.27-alpine | Out-Null
    if ($LASTEXITCODE -ne 0) { Escribir "No se pudo arrancar el enrutador (¿puerto 5004 o 7004 ocupado?)" Red; exit 1 }
    Start-Sleep -Seconds 1
    Escribir "[4/6] Enrutador creado: todo el tráfico va a $destino" Green
} else {
    CambiarTrafico $destino $Version
    Escribir "[4/6] Cambio del tráfico: el enrutador ahora apunta a $destino (nginx -s reload)" Green
}

# --- 5. Smoke test post-despliegue, por el enrutador (como un cliente) -----------------------------
$v = VersionEn 5004
if ($v -ne $Version) {
    Escribir "[5/6] Smoke test por el enrutador: /version = '$v', se esperaba '$Version'" Red
    if ($activo) { CambiarTrafico $activo.color $activo.version; Escribir "ROLLBACK AUTOMÁTICO: el tráfico vuelve a $($activo.color) ($($activo.version))" Yellow }
    exit 1
}
Escribir "[5/6] Smoke test por el enrutador (puerto 5004): /version = $v" Green

# --- 6. Métricas: tasa de errores con tráfico real ------------------------------------------------
$errores = 0
for ($i = 0; $i -lt $Solicitudes; $i++) {
    try {
        $r = Invoke-WebRequest "http://localhost:5004/pagos" -TimeoutSec 3 -SkipHttpErrorCheck
        if ($r.StatusCode -ge 500) { $errores++ }
    } catch { $errores++ }
    Start-Sleep -Milliseconds 50
}
$tasa = $errores / $Solicitudes
$texto = "[6/6] Métricas con $Solicitudes solicitudes por el enrutador: $errores errores ({0:P1}) · umbral {1:P0}" -f $tasa, $UmbralErrores
if ($tasa -gt $UmbralErrores) {
    Escribir $texto Red
    if ($activo) {
        CambiarTrafico $activo.color $activo.version
        Escribir "ROLLBACK AUTOMÁTICO: el tráfico vuelve a $($activo.color) ($($activo.version))" Yellow
        Escribir "RESULTADO: ROLLBACK · activo = $($activo.color) ($($activo.version)) · $destino ($Version) queda encendido para revisar sus logs" Yellow
    } else {
        Escribir "RESULTADO: PRIMER DESPLIEGUE CON ERRORES · no hay versión anterior a la cual volver" Red
    }
    exit 1
}
Escribir $texto Green
if ($activo) { Escribir "RESULTADO: DESPLIEGUE OK · activo = $destino ($Version) · $($activo.color) ($($activo.version)) queda encendido para revertir al instante" Green }
else { Escribir "RESULTADO: PRIMER DESPLIEGUE OK · activo = $destino ($Version)" Green }
exit 0
