// Clase 6 · Observabilidad · lo que el CLIENTE siente: cuánto tarda cada solicitud de pedidos.
// Mide cada solicitud a /api/v1/pedidos (crear y validar) y la entrega a MetricasCloudWatch, que cada 10 s
// publica LatenciaPedidosP50, P95 y P99. Cuenta además las solicitudes y las que terminan en error 5xx.
using System.Diagnostics;

namespace ApiGateway.BFF.Observabilidad;

public class MedirPedidosMiddleware(RequestDelegate siguiente, MetricasCloudWatch metricas)
{
    public async Task InvokeAsync(HttpContext http)
    {
        if (!http.Request.Path.StartsWithSegments("/api/v1/pedidos") || http.Request.Method != "POST")
        {
            await siguiente(http);
            return;
        }

        var reloj = Stopwatch.StartNew();
        try
        {
            await siguiente(http);
        }
        finally
        {
            reloj.Stop();
            metricas.RegistrarLatencia("LatenciaPedidos", reloj.Elapsed.TotalMilliseconds);
            metricas.Contar("Solicitudes");
            if (http.Response.StatusCode >= 500) metricas.Contar("Errores5xx");
        }
    }
}
