// Clase 6 · Observabilidad · el TABLERO del sistema.
//   GET /tablero        → la página (wwwroot/tablero.html): cinco métricas y el estado de las alarmas.
//   GET /tablero/datos  → lo que la página dibuja, leído de CloudWatch (LocalStack) con GetMetricData y DescribeAlarms.
// En AWS real, el mismo tablero existe como «dashboard» de CloudWatch: lo crea la plantilla
// Infrastructure/cloudformation/observabilidad.yml. LocalStack guarda el dashboard pero no lo dibuja; por eso
// el kit trae esta página, que pide los mismos datos con el mismo SDK.
using Amazon.CloudWatch;
using Amazon.CloudWatch.Model;
using Microsoft.AspNetCore.Mvc;

namespace ApiGateway.BFF.Observabilidad;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
public class TableroController(IAmazonCloudWatch cloudWatch, IWebHostEnvironment entorno) : ControllerBase
{
    // Las métricas del tablero: (id, nombre, servicio, estadística, título para la página).
    private static readonly (string Id, string Metrica, string Servicio, string Estadistica, string Titulo)[] Paneles =
    [
        ("creados", "PedidosCreados", "pedidos", "Sum", "Pedidos creados (cada 10 s)"),
        ("cancelados", "PedidosCancelados", "pedidos", "Sum", "Pedidos cancelados (cada 10 s)"),
        ("p50", "LatenciaPedidosP50", "gateway", "Maximum", "Latencia de pedidos P50 (ms)"),
        ("p95", "LatenciaPedidosP95", "gateway", "Maximum", "Latencia de pedidos P95 (ms)"),
        ("p99", "LatenciaPedidosP99", "gateway", "Maximum", "Latencia de pedidos P99 (ms)"),
        ("notificaciones", "NotificacionesEnviadas", "notificaciones", "Sum", "Notificaciones enviadas (cada 10 s)"),
        ("fallidas", "NotificacionesFallidas", "notificaciones", "Sum", "Envíos fallidos (cada 10 s)"),
        ("presupuestoEnvio", "ConsumoPresupuestoEnvio", "notificaciones", "Maximum", "SLO 1 · consumo del presupuesto de envío"),
        ("presupuestoLatencia", "ConsumoPresupuestoLatencia", "notificaciones", "Maximum", "SLO 2 · consumo del presupuesto de latencia"),
    ];

    [HttpGet("/tablero")]
    public IActionResult Pagina() =>
        PhysicalFile(Path.Combine(entorno.ContentRootPath, "wwwroot", "tablero.html"), "text/html; charset=utf-8");

    [HttpGet("/tablero/datos")]
    public async Task<IActionResult> Datos(CancellationToken ct)
    {
        var fin = DateTime.UtcNow;
        var consultas = Paneles.Select(p => new MetricDataQuery
        {
            Id = p.Id,
            MetricStat = new MetricStat
            {
                Metric = new Metric
                {
                    Namespace = MetricasCloudWatch.EspacioNombres, MetricName = p.Metrica,
                    Dimensions = [new Dimension { Name = "Servicio", Value = p.Servicio }],
                },
                Period = 10, Stat = p.Estadistica,
            },
        }).ToList();

        var datos = await cloudWatch.GetMetricDataAsync(new GetMetricDataRequest
        {
            MetricDataQueries = consultas, StartTime = fin.AddMinutes(-5), EndTime = fin.AddSeconds(10),
        }, ct);
        var alarmas = await cloudWatch.DescribeAlarmsAsync(new DescribeAlarmsRequest(), ct);

        return Ok(new
        {
            hora = fin,
            paneles = Paneles.Select(p =>
            {
                var r = datos.MetricDataResults.FirstOrDefault(x => x.Id == p.Id);
                var puntos = r is null ? [] : r.Timestamps.Zip(r.Values, (t, v) => new { t, v }).OrderBy(x => x.t).ToList();
                return new { p.Id, p.Titulo, p.Metrica, p.Servicio, puntos };
            }),
            alarmas = (alarmas.MetricAlarms ?? []).Select(a => new
            {
                nombre = a.AlarmName, estado = a.StateValue?.Value, motivo = a.StateReason,
                descripcion = a.AlarmDescription, metrica = a.MetricName, umbral = a.Threshold,
                desde = a.StateUpdatedTimestamp,
            }),
        });
    }
}
