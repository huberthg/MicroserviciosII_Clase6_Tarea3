// NotificationService · puerto 5003 · Clase 3.
//   Por dentro: un consumidor (BackgroundService) que lee la cola SQS «pedidos-notificar».
//   Por fuera: unos endpoints REST de apoyo para la clase (no pasan por el gateway):
//     GET  /notificaciones                      → lo que ya se envió
//     GET  /colas                               → mensajes en pedidos-notificar y en su DLQ
//     POST /simulacion/correo-caido?activo=true → cada envío falla (para ver reintentos y DLQ)
//     POST /simulacion/fallo-envio?tasa=0.3     → el 30 % de los envíos falla al azar (Tarea 3)
//     POST /dlq/reprocesar                      → devuelve los mensajes de la DLQ a la cola
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.CloudWatch;
using NotificationService.Mensajeria;
using NotificationService.Observabilidad;
using NotificationService.Notificaciones;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("System.Net.Http", Serilog.Events.LogEventLevel.Warning)
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();
var config = builder.Configuration;

// Cliente de SQS apuntando a LocalStack. Con AWS real se quita ServiceURL y se usan credenciales reales.
builder.Services.AddSingleton<IAmazonSQS>(_ =>
    new AmazonSQSClient(
        new BasicAWSCredentials("test", "test"),
        new AmazonSQSConfig
        {
            ServiceURL = config["AWS:ServiceURL"],          // http://localstack:4566
            AuthenticationRegion = config["AWS:Region"],     // us-east-1
        }));
builder.Services.AddSingleton<ServicioCorreo>();
builder.Services.AddSingleton<ControlDuplicados>();
builder.Services.AddSingleton<ReprocesadorDlq>();
builder.Services.AddHostedService<ConsumidorPedidos>();

// Clase 6 · trazas (Jaeger) y métricas propias (CloudWatch en LocalStack).
builder.Services.AddSingleton<IAmazonCloudWatch>(_ =>
    new AmazonCloudWatchClient(
        new BasicAWSCredentials("test", "test"),
        new AmazonCloudWatchConfig { ServiceURL = config["AWS:ServiceURL"], AuthenticationRegion = config["AWS:Region"] }));
builder.Services.AddSingleton<MetricasCloudWatch>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MetricasCloudWatch>());
builder.Services.AgregarTelemetria(config, "notificaciones");

var app = builder.Build();

// Tarea 3 · dos SLO de Notificaciones y el consumo del presupuesto de error de cada uno (cada 10 s, ventana de 60 s):
//   SLO 1 · el 99 % de los envíos se completa      → bueno = enviada, malo = intento fallido
//   SLO 2 · el 95 % se envía en menos de 500 ms    → bueno = rápida,  malo = lenta (desde la creación del pedido)
var metricas = app.Services.GetRequiredService<MetricasCloudWatch>();
var presupuestoEnvio = new PresupuestoError(config.GetValue("Observabilidad:SloEnvio", 0.99));
var presupuestoLatencia = new PresupuestoError(config.GetValue("Observabilidad:SloLatencia", 0.95));
metricas.Declarar("NotificacionesEnviadas", "NotificacionesFallidas", "NotificacionesRapidas", "NotificacionesLentas");
metricas.Derivadas = v =>
[
    ("ConsumoPresupuestoEnvio",
        presupuestoEnvio.Consumir(v.GetValueOrDefault("NotificacionesEnviadas"), v.GetValueOrDefault("NotificacionesFallidas")),
        Amazon.CloudWatch.StandardUnit.None),
    ("ConsumoPresupuestoLatencia",
        presupuestoLatencia.Consumir(v.GetValueOrDefault("NotificacionesRapidas"), v.GetValueOrDefault("NotificacionesLentas")),
        Amazon.CloudWatch.StandardUnit.None),
];

app.MapGet("/health", () => Results.Ok(new { estado = "ok", servicio = "NotificationService" }));

app.MapGet("/notificaciones", (ServicioCorreo correo) => Results.Ok(correo.Enviadas));

app.MapGet("/colas", async (ReprocesadorDlq dlq, CancellationToken ct) => Results.Ok(await dlq.ContarAsync(ct)));

app.MapPost("/simulacion/correo-caido", (bool activo, ServicioCorreo correo, ILogger<Program> log) =>
{
    correo.CorreoCaido = activo;
    log.LogWarning("Simulación: correo {Estado}", activo ? "CAÍDO (cada envío falla)" : "funcionando");
    return Results.Ok(new { correoCaido = activo });
});

// Tarea 3: el canal falla al azar con esa tasa (0 a 1). Ejemplo: POST /simulacion/fallo-envio?tasa=0.3
app.MapPost("/simulacion/fallo-envio", (double tasa, ServicioCorreo correo, ILogger<Program> log) =>
{
    correo.TasaFallo = Math.Clamp(tasa, 0, 1);
    log.LogWarning("Simulación: el canal falla el {Tasa:P0} de los envíos", correo.TasaFallo);
    return Results.Ok(new { tasaFallo = correo.TasaFallo });
});

app.MapPost("/dlq/reprocesar", async (ReprocesadorDlq dlq, CancellationToken ct) =>
    Results.Ok(new { devueltos = await dlq.ReprocesarAsync(ct) }));

Log.Information("NotificationService escuchando en http://localhost:5003");
app.Run();
