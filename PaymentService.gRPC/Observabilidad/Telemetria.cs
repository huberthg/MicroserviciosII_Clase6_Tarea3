// Clase 6 · Observabilidad · TRAZAS con OpenTelemetry.
// Cada servicio registra «spans» (tramos con inicio, fin y atributos) y los envía a Jaeger (puerto 4317, OTLP).
// Jaeger los junta por traceId y dibuja la cascada de una solicitud: es el mismo papel que cumple AWS X-Ray.
// Para enviarlos a X-Ray en AWS real no se toca este código: se pone un ADOT Collector (AWS Distro for
// OpenTelemetry) en lugar de Jaeger y se cambia solo la dirección de Telemetria:Otlp.
using System.Diagnostics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace PaymentService.gRPC.Observabilidad;

public static class Telemetria
{
    // Nombre de la fuente de spans propios (los que no crea ASP.NET Core ni HttpClient, p. ej. SNS y SQS).
    public const string Fuente = "ECommerceGRPC";
    public static readonly ActivitySource Actividades = new(Fuente);

    public static IServiceCollection AgregarTelemetria(this IServiceCollection services, IConfiguration config, string servicio)
    {
        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(servicio))          // el nombre que muestra Jaeger
            .WithTracing(t => t
                .AddSource(Fuente)
                // Una llamada de SALIDA que no cuelga de ninguna solicitud (el sondeo de una cola cada 20 s, el envío
                // de métricas cada 10 s) no se registra: sería ruido. Lo demás sigue la decisión de su span padre.
                .SetSampler(new ParentBasedSampler(new SinSalidasSueltas()))
                // Spans de ENTRADA: cada solicitud REST o gRPC que recibe este servicio (menos /health).
                .AddAspNetCoreInstrumentation(o => o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health"))
                // Spans de SALIDA: cada llamada HTTP o gRPC que hace este servicio.
                .AddHttpClientInstrumentation(o =>
                {
                    // Nombre legible: «→ /products.v1.ProductService/GetProduct» o «→ localstack» (SNS, SQS).
                    o.EnrichWithHttpRequestMessage = (span, req) => span.DisplayName =
                        req.RequestUri is { AbsolutePath: not "/" } u ? $"→ {u.AbsolutePath}" : $"→ {req.RequestUri?.Host}";
                })
                .AddOtlpExporter(o => o.Endpoint = new Uri(config["Telemetria:Otlp"] ?? "http://jaeger:4317")));
        return services;
    }

    // Muestreador de las trazas que EMPIEZAN aquí: descarta las que empiezan con una llamada de salida (Client).
    private sealed class SinSalidasSueltas : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters p) =>
            new(p.Kind == ActivityKind.Client ? SamplingDecision.Drop : SamplingDecision.RecordAndSample);
    }
}
