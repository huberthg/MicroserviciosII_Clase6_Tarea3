# ECommerceGRPC · repositorio base del curso (Asincrónico 3, Clases 5 y 6)

Microservicios Resilientes con .NET Core y AWS, Nivel 2 (CPIC, 2026). Es el sistema de la Clase 4 ya resuelto: gateway REST con JWT, servicios gRPC, mensajería con SNS y SQS (LocalStack), Polly y la saga del pedido.

## Qué hace el workflow

`.github/workflows/build.yml` corre en cada `push`: restaura, compila la solución y ejecuta `dotnet test` sobre `Pruebas/`.

| Prueba | Qué comprueba | Necesita el secreto |
|---|---|---|
| `Un_servicio_caido_recibe_un_intento_y_tres_reintentos` | El reintento de Polly del gateway | No |
| `Despues_de_varios_fallos_el_circuito_se_abre_y_falla_sin_llamar` | El circuit breaker del gateway | No |
| `El_gateway_firma_y_valida_un_token_con_el_secreto_JWT_CLAVE` | Que el token se firma con la clave del secreto | **Sí: `JWT_CLAVE`, 32 caracteres o más** |

Sin el secreto, el workflow queda en rojo con el mensaje `Falta el secreto JWT_CLAVE`. Los pasos para su fork están en la guía del Asincrónico 3, en Classroom.

## Probar en su máquina

```powershell
$env:JWT_CLAVE = "una-clave-local-de-32-caracteres-o-mas"
dotnet test Pruebas/ECommerceGRPC.Pruebas.csproj
```

Para levantar todo el sistema: en `Infrastructure`, `docker compose up -d --build`. Las claves de `appsettings.json` y de `docker-compose.yml` son de desarrollo local: nunca las use fuera de su máquina.

## Clase 5 · Pipeline de Pagos y despliegue Blue-Green

| Archivo | Qué hace |
|---|---|
| `.github/workflows/pagos.yml` | Pipeline de Pagos: prueba, publica la imagen en `ghcr.io/<usuario>/pagos-grpc`, hace el smoke test de la imagen y abre un issue de alerta si algo falla |
| `Despliegue/Desplegar-BlueGreen.ps1` | Despliega una imagen en la copia inactiva (azul o verde), la prueba, cambia el tráfico y hace rollback si los errores pasan del 5 % |
| `Despliegue/Probar-Trafico.ps1` | Tráfico continuo por el enrutador: cuenta cuántas solicitudes fallan durante el cambio |
| `Despliegue/Revertir.ps1` | Rollback manual a la otra copia, si está sana |
| `Despliegue/Apagar-BlueGreen.ps1` | Apaga el enrutador, azul y verde |

```powershell
docker build -t ecommerce-grpc/pagos:v1 PaymentService.gRPC
.\Despliegue\Desplegar-BlueGreen.ps1 -Imagen ecommerce-grpc/pagos:v1
```

Puertos: enrutador 5004 (HTTP) y 7004 (gRPC) · azul 5014 · verde 5024.

---

Elaborado por Jairo Alberto Zúñiga Gómez © 2026

## Clase 6 · Observabilidad: trazas, métricas, alarmas y tablero

```powershell
cd Infrastructure
docker compose up -d --build
```

| Dónde | Qué se ve |
|---|---|
| http://localhost:16686 | **Jaeger**: cada solicitud como una cascada de spans, servicio por servicio (el papel de AWS X-Ray) |
| http://localhost:5000/tablero | **Tablero**: cinco métricas de CloudWatch (LocalStack) y el estado de las dos alarmas |

| Archivo | Qué hace |
|---|---|
| `*/Observabilidad/Telemetria.cs` | OpenTelemetry en cada servicio: spans de entrada y de salida, enviados a Jaeger por OTLP |
| `OrderService.gRPC/Observabilidad/PropagacionTraza.cs` y `Mensajeria/PublicadorPedidos.cs` | Copia el `traceparent` en los atributos del mensaje SNS y lo lee al consumir: la traza cruza la cola |
| `*/Observabilidad/MetricasCloudWatch.cs` | Acumula contadores y latencias y cada 10 s los publica con `PutMetricData` (P50, P95 y P99 incluidos) |
| `ApiGateway.BFF/Observabilidad/` | Mide la latencia de los pedidos y sirve el tablero (`/tablero` y `/tablero/datos`) |
| `Infrastructure/cloudformation/observabilidad.yml` | Observabilidad como código: tema SNS de alarmas, alarma reactiva, alarma predictiva y dashboard |
| `Medir-Latencia.ps1` | 100 validaciones de un pedido de 5 líneas: P50, P95, P99 e histograma |
| `Generar-Carga.ps1` | Crea pedidos durante un rato; con `-TasaRechazo` Pagos rechaza una parte de los cobros |

Dos interruptores, que se fijan antes de `docker compose up -d` (en la carpeta `Infrastructure`):

```powershell
$env:PROPAGAR = "false"   # la traza no se copia en los mensajes (por defecto, sí)
$env:PARALELO = "true"    # Pedidos consulta las líneas en paralelo (por defecto, una tras otra)
docker compose up -d
```

Para volver a los valores por defecto: `Remove-Item Env:PROPAGAR, Env:PARALELO` y otra vez `docker compose up -d`.

**Después de recrear Pedidos, reinicie Pagos y Productos** antes de generar carga: `docker restart c6-payment-grpc c6-product-grpc`. Pedidos numera en memoria y vuelve a empezar en 1001; Pagos recuerda los cobros de esos números y no los rechaza (la carrera de alarmas no suena), y Productos toma las reservas como mensajes repetidos.

`Ver-Trazas.py` (Python 3, sin paquetes extra) lista en la terminal las trazas de Jaeger de los últimos segundos: `python Ver-Trazas.py 60 --pedido` (cuántas trazas y spans tiene cada pedido) o `--barras` (la cascada en texto).

## Observabilidad

Cada notificación es **una sola traza** en Jaeger (Gateway → Pedidos → SNS/SQS → Notificaciones), un tablero muestra las métricas con P50, P95 y P99, y dos alarmas predictivas, definidas en `Infrastructure/cloudformation/observabilidad.yml`, vigilan los dos SLO. El costo en AWS está en [COSTOS.md](COSTOS.md).

### 1. Traza completa en Jaeger

![Traza de una notificación](docs/traza-completa.jpg)

Abrir http://localhost:16686, servicio `gateway`, y entrar a una traza de `POST /api/v1/pedidos`: debe mostrar spans de `gateway`, `pedidos` y `notificaciones` en la misma traza (el consumidor cuelga del pedido porque el `traceparent` viaja en los atributos del mensaje SNS/SQS).

### 2. Tablero con carga

![Tablero con carga](docs/tablero-con-carga.jpg)

http://localhost:5000/tablero (`.\Generar-Carga.ps1`). Nueve métricas, entre ellas las cinco de negocio: pedidos creados, pedidos cancelados, notificaciones enviadas, latencia (P50, P95 y P99) y consumo del presupuesto de error de cada SLO.

### 3. Los dos SLO

| # | Objetivo | Métrica de consumo | Alarma predictiva | Umbral |
|---|---|---|---|---|
| 1 | El **99 %** de las notificaciones se envía | `ConsumoPresupuestoEnvio` | `Predictiva-EnvioNotificaciones` | 14,4 durante 2 periodos |
| 2 | El **95 %** de las notificaciones se envía en **menos de 500 ms** desde que se crea el pedido | `ConsumoPresupuestoLatencia` | `Predictiva-LatenciaNotificaciones` | 6 durante 2 periodos |

Consumo del presupuesto = (tasa de fallas en la ventana de 60 s) / (1 − SLO). Vale 1 cuando se falla justo al ritmo permitido.

**Por qué esos umbrales**

- **99 % de envío:** una notificación perdida es un cliente que no se entera de su pedido; 1 % (10 000 de 1 M al mes) es tolerable, más no. Los reintentos de la cola (3 intentos) ya absorben fallas pasajeras, así que lo que llega a «fallido» merece atención.
- **500 ms al 95 %:** el envío es asíncrono, pero un cliente espera ver la confirmación casi al instante. En el kit la mediana es de decenas de ms, así que 500 ms deja margen para picos sin ser laxo; se usa el 95 % y no el 99 % porque un envío que necesitó reintento tarda ≥ 5 s (visibility timeout) y no debe pesar tanto como una pérdida.
- **14,4 para el SLO 1:** a ese ritmo el presupuesto de 30 días se gasta en ≈ 2 días (30 / 14,4); es el umbral clásico de «avisar ya».
- **6 para el SLO 2:** el presupuesto es del 5 %, por lo que el consumo máximo posible es 20 y 14,4 exigiría que el 72 % de los envíos fuera lento. Con 6 la alarma salta con más del 30 % de envíos lentos sostenido (el presupuesto dura ≈ 5 días).
- **2 periodos seguidos:** un solo punto alto no basta; evita alarmas por un pico aislado.

### 4. Forzar un problema y ver la alarma en ALARM

```powershell
.\Generar-Carga.ps1 -Segundos 120 -TasaFalloEnvio 0.3     # el canal falla el 30 % de los envíos
docker exec c6-localstack awslocal cloudwatch describe-alarms --query "MetricAlarms[].[AlarmName,StateValue]" --output table
```

Con 30 % de fallas el consumo del SLO 1 es 30 (> 14,4): la alarma pasa a ALARM en ≈ 20 s. Al terminar la carga el script deja la tasa en 0 y, al salir las fallas de la ventana de 60 s, vuelve a OK.

```
------------------------------------------------
|                DescribeAlarms                |
+-------------------------------------+--------+
|  Predictiva-EnvioNotificaciones     |  ALARM |
|  Predictiva-LatenciaNotificaciones  |  OK    |
|  Reactiva-PedidosCancelados         |  OK    |
+-------------------------------------+--------+
```

Comprobar las alarmas al levantar desde cero: `docker compose down -v; docker compose up -d --build` y luego el mismo `describe-alarms` (debe listar las tres alarmas creadas por la plantilla).

### 5. Qué cambiaría para enviar las trazas a X-Ray en AWS

- **Exportador:** hoy OpenTelemetry envía por OTLP a Jaeger (`Telemetria__Otlp`). En AWS se apunta el mismo OTLP al **AWS Distro for OpenTelemetry (ADOT) Collector** (sidecar o servicio), que reenvía a X-Ray; el código de los servicios no cambia.
- **IDs de traza:** X-Ray exige IDs con la hora en los primeros 4 bytes; se agrega el generador de IDs de X-Ray (`AWSXRayIdGenerator`) en `Telemetria.cs`.
- **Propagación:** se agrega el propagador `AWSXRayPropagator` (encabezado `X-Amzn-Trace-Id`) junto con W3C `traceparent`; en SNS/SQS, X-Ray puede usar el atributo de sistema `AWSTraceHeader`.
- **Permisos:** el rol de cada servicio necesita `xray:PutTraceSegments` y `xray:PutTelemetryRecords` (política `AWSXRayDaemonWriteAccess`).
- **Muestreo:** se define la regla de muestreo del 5 % + errores de [COSTOS.md](COSTOS.md) en X-Ray, en lugar de muestrear el 100 % como en el kit.
- **Credenciales y endpoints:** se quitan `ServiceURL` y las credenciales `test/test` de los clientes AWS (rol IAM), y el periodo de las métricas pasa de 10 s a 60 s.
