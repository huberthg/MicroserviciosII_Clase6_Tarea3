// PaymentService.gRPC · servicio de Pagos SIMULADO (Clase 4) · desplegado con Blue-Green (Clase 5).
//   Puerto 7004 (HTTP/2): el contrato gRPC (Protos/payment.proto). Lo llama la saga de OrderService.
//   Puerto 5004 (HTTP/1.1): endpoints de apoyo (no pasan por el gateway):
//     GET  /health                              → 200 si el servicio está sano (lo usa el smoke test)
//     GET  /version                             → versión y color de esta copia (Clase 5)
//     GET  /pagos                               → los pagos cobrados
//     POST /simulacion/pagos?tasaRechazo=0.5    → proporción de pagos que se rechazan (0 a 1)
//
// Clase 5 · Variables de entorno que pone el despliegue:
//   APP_VERSION                  → la versión que se despliega (en el pipeline, el commit)
//   APP_COLOR                    → azul o verde: en qué copia del Blue-Green corre
//   Simulacion__SaludRota=true   → defecto simulado: /health responde 503 (el smoke test lo detecta)
//   Simulacion__TasaFallas=0.4   → defecto simulado: el 40 % de las solicitudes falla con 500
//                                  (/health sigue en 200: solo lo detectan las métricas después del cambio)
using PaymentService.gRPC.Observabilidad;
using PaymentService.gRPC.Services;
using PaymentService.gRPC.Simulacion;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();

builder.Services.AddSingleton<SimuladorPagos>();
builder.Services.AddGrpc(options => options.EnableDetailedErrors = true);
builder.Services.AddGrpcReflection();
// Clase 4: servicio de salud estándar de gRPC (grpc.health.v1). El gateway lo consulta en /health/ready.
builder.Services.AddGrpcHealthChecks(o => o.UseHealthChecksCache = false)   // responde en el momento, sin caché
    .AddCheck("proceso", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy());

// Clase 6: trazas con OpenTelemetry hacia Jaeger (Observabilidad/Telemetria.cs).
builder.Services.AgregarTelemetria(builder.Configuration, "pagos");

var app = builder.Build();

var version = app.Configuration["APP_VERSION"] ?? "local";
var color = app.Configuration["APP_COLOR"] ?? "sin-color";
var iniciado = DateTime.UtcNow;

app.MapGrpcService<PaymentGrpcService>();
app.MapGrpcReflectionService();
app.MapGrpcHealthChecksService();

app.MapGet("/health", (SimuladorPagos s) => s.SaludRota
    ? Results.Json(new { estado = "falla", servicio = "PaymentService.gRPC", version }, statusCode: 503)
    : Results.Ok(new { estado = "ok", servicio = "PaymentService.gRPC", version }));

// Clase 5: qué versión atiende y en qué color. Probar-Trafico.ps1 lo consulta varias veces por segundo.
app.MapGet("/version", (SimuladorPagos s) => s.FallaAhora()
    ? Results.Json(new { error = "Falla simulada de la versión " + version }, statusCode: 500)
    : Results.Ok(new { servicio = "PaymentService.gRPC", version, color, iniciado }));

app.MapGet("/pagos", (SimuladorPagos s) => s.FallaAhora()
    ? Results.Json(new { error = "Falla simulada de la versión " + version }, statusCode: 500)
    : Results.Ok(s.Pagos));

app.MapPost("/simulacion/pagos", (double tasaRechazo, SimuladorPagos s, ILogger<Program> log) =>
{
    if (tasaRechazo is < 0 or > 1)
        return Results.BadRequest(new { error = "tasaRechazo va de 0 a 1." });
    s.TasaRechazo = tasaRechazo;
    log.LogWarning("Simulación: se rechaza el {Porcentaje:0} % de los pagos", tasaRechazo * 100);
    return Results.Ok(new { tasaRechazo });
});

var sim = app.Services.GetRequiredService<SimuladorPagos>();
if (sim.SaludRota) Log.Warning("Defecto simulado: /health responde 503");
if (sim.TasaFallas > 0) Log.Warning("Defecto simulado: falla el {Porcentaje:0} % de las solicitudes", sim.TasaFallas * 100);
Log.Information("PaymentService.gRPC {Version} ({Color}) escuchando en 7004 (gRPC) y en 5004 (HTTP)", version, color);
app.Run();
