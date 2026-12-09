# COSTOS · Observabilidad del Sistema de Notificaciones en AWS (us-east-1)

Estimación mensual para **1 000 000 de notificaciones al mes** (≈ 0,4 por segundo en promedio). Cada notificación es un pedido: pasa por Gateway, Pedidos, SNS, SQS y Notificaciones. Se calcula a **precio de lista, sin capa gratuita**, para que la cifra sirva también cuando la cuenta ya la consumió.

> Precios contrastados el 9 de diciembre de 2026 con las páginas oficiales de la columna «Fuente»; AWS los ajusta, así que conviene releerlos el día de la entrega. Dos salvedades:
> - **`PutMetricData`:** la tabla de costos de CloudWatch lo da a 0,01 USD por **1 000** solicitudes (la cifra usada aquí), pero la página de precios lo escribe como «0,01 USD/M». Si fuera por millón, esa fila costaría ≈ 0,001 USD y el total bajaría a ≈ 15,90 USD; se dejó el supuesto más caro.
> - **X-Ray:** AWS describe además un modelo nuevo de indexación de spans (resúmenes de trazas, con el primer 1 % indexado sin cargo). Aquí se usa el cobro clásico por traza registrada (5,00 USD por millón), que sigue vigente.

## 1. Costo mensual

| Servicio | Qué se paga | Cantidad al mes | Precio unitario | Costo | Fuente |
|---|---|---|---|---|---|
| X-Ray (trazas) | Trazas registradas, **al 100 %** | 1 000 000 (una traza por notificación, cruza la cola) | 5,00 USD por millón | **5,00** | https://aws.amazon.com/xray/pricing/ |
| CloudWatch · métricas | Métricas personalizadas (cada nombre + dimensión) | 18 | 0,30 USD por métrica (primeras 10 000) | **5,40** | https://aws.amazon.com/cloudwatch/pricing/ |
| CloudWatch · API de métricas | `PutMetricData`: 3 servicios × 1 llamada por minuto | 129 600 | 0,01 USD por 1 000 solicitudes | **1,30** | https://aws.amazon.com/cloudwatch/pricing/ |
| CloudWatch · alarmas | Alarmas estándar (periodo de 60 s): 1 reactiva + 2 predictivas | 3 | 0,10 USD por alarma | **0,30** | https://aws.amazon.com/cloudwatch/pricing/ |
| CloudWatch · tablero | Un dashboard | 1 | 3,00 USD por dashboard | **3,00** | https://aws.amazon.com/cloudwatch/pricing/ |
| SQS | Solicitudes (publicar entrega de SNS no cuenta): recibir + borrar para 2 colas ≈ 4 M, más ≈ 0,26 M de sondeos vacíos (long polling de 20 s), sin agrupar mensajes | ≈ 4 260 000 | 0,40 USD por millón | **1,70** | https://aws.amazon.com/sqs/pricing/ |
| SNS | Publicaciones al tema `pedidos-creados` (la entrega a SQS no se cobra) | 1 000 000 | 0,50 USD por millón | **0,50** | https://aws.amazon.com/sns/pricing/ |
| **Total** | | | | **17,20 USD** | |

Notas de la tabla:

- **Periodo de 60 s, no de 10 s.** El kit publica cada 10 s porque la demostración lo necesita. En AWS real se usa 60 s: con 10 s, `PutMetricData` costaría 6 veces más (≈ 7,78 USD) y las alarmas de alta resolución cuestan 0,30 USD cada una en vez de 0,10. La plantilla ya lo prevé con el parámetro `Periodo`.
- **Las 18 métricas:** Pedidos (4: creados, confirmados, cancelados, consumo del presupuesto), Gateway (5: solicitudes, errores 5xx, latencia P50, P95 y P99), Notificaciones (9: enviadas, fallidas, rápidas, lentas, latencia P50, P95 y P99, consumo del presupuesto de envío y de latencia).
- **Lo que más pesa no es la traza**, sino las métricas y el tablero (≈ 8,40 de 17,20): son un costo fijo que no baja con el volumen.
- Las lecturas de X-Ray (consola) cuestan 0,50 USD por millón de trazas recuperadas o escaneadas; con unas decenas de miles de trazas consultadas al mes es menos de 0,02 USD y no se incluyó.

## 2. Muestreo de trazas

**Recomendación: 5 % de las solicitudes normales + el 100 % de las que terminan en error**, con una regla de muestreo de X-Ray (`fixed_rate: 0.05`, `reservoir_size: 1`) y la decisión de muestrear los errores tomada por el servicio al fallar.

| Estrategia | Trazas al mes | Costo de X-Ray | Ahorro |
|---|---|---|---|
| 100 % | 1 000 000 | 5,00 | — |
| 5 % + errores (≈ 1 % de fallas) | ≈ 60 000 | 0,30 | **4,70 USD (94 %)** |

Por qué ese porcentaje: con 1 M de notificaciones, el 5 % son 50 000 trazas, de sobra para ver la forma de la latencia (P50, P95 y P99 de las trazas normales salen estables con miles de muestras). Lo que no se puede perder son las trazas de los fallos, que son las que se abren en una investigación; por eso los errores no se muestrean. Las **métricas** (que sí cuentan todo) siguen midiendo el 100 % y son las que disparan las alarmas, así el muestreo no esconde un incidente.

## 3. Optimización medida

**Lentitud vista en Jaeger:** la validación de un pedido de 5 líneas consulta a Productos una línea tras otra (cascada en «escalera» dentro del span de Pedidos).

**Qué cambió:** Pedidos valida las líneas **en paralelo** (`Optimizacion__ValidarEnParalelo=true`, variable `PARALELO` en `Infrastructure/docker-compose.yml`). Las cinco consultas se solapan en vez de sumarse.

**Cómo se midió** (misma carga antes y después, en la carpeta del proyecto):

```powershell
cd Infrastructure; Remove-Item Env:PARALELO -ErrorAction SilentlyContinue; docker compose up -d --build
cd ..; .\Medir-Latencia.ps1 -Veces 200          # ANTES  (una línea tras otra)

cd Infrastructure; $env:PARALELO = "true"; docker compose up -d
cd ..; .\Medir-Latencia.ps1 -Veces 200          # DESPUÉS (en paralelo)
```

| Latencia de validar un pedido de 5 líneas (200 solicitudes) | Antes (secuencial) | Después (paralelo) | Mejora |
|---|---|---|---|
| P50 | 235 ms | 60 ms | −74 % |
| P95 | 635 ms | 461 ms | −27 % |
| P99 | 642 ms | 466 ms | −27 % |
| Promedio | 313 ms | 139 ms | −56 % |

Ambas corridas: 200 solicitudes, 0 errores, mismo equipo y mismo stack (solo se recreó el contenedor de Pedidos con `PARALELO=true`).

**Por qué el P50 mejora más que el P95/P99:** el kit simula que una de cada 25 consultas a Productos tarda 400 ms más (`Demo__LentoCada=25`), y con 5 consultas por pedido eso cae en 1 de cada 5 solicitudes (el 20 %, las 40 de 200 de la cola lenta). En paralelo, esa consulta lenta ya no se suma a las otras cuatro, pero sigue marcando la latencia de la solicitud: por eso la cola baja ≈ 175 ms (las cuatro consultas de 40 ms que dejaron de esperarse en fila) y no desaparece. El siguiente paso lógico sería atacar esa consulta lenta (caché o un tiempo de espera más corto con reintento).

**Efecto en costos:** ninguno directo en la factura (no cambia el número de llamadas, solo cuándo ocurren); el beneficio es menor latencia, más margen frente al SLO de 500 ms y menos tiempo de conexiones abiertas.
