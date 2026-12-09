// Clase 6 · Observabilidad · cómo una traza CRUZA una cola.
// HTTP y gRPC llevan la traza solos: el encabezado «traceparent» viaja en cada llamada.
// Un mensaje de SNS/SQS no es una llamada: si nadie copia el traceparent dentro del mensaje, el consumidor
// empieza una traza NUEVA y en Jaeger el pedido aparece partido en varias trazas.
// Aquí se copia en los atributos del mensaje (MessageAttributes) al publicar, y se lee al consumir.
// Con RawMessageDelivery=true, SNS entrega esos atributos a cada cola suscrita.
using System.Diagnostics;
using Amazon.SQS.Model;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

namespace NotificationService.Observabilidad;

public static class PropagacionTraza
{
    // ¿Se copia la traza dentro de los mensajes? En el kit, sí. La demostración lo apaga con PROPAGAR=false.
    public static bool Activa(IConfiguration config) =>
        !string.Equals(config["Telemetria:PropagarEnMensajes"], "false", StringComparison.OrdinalIgnoreCase);

    // CONSUMIDOR: abre el span de «procesar el mensaje». Si el mensaje trae traceparent, el span es HIJO
    // del span que lo publicó (misma traza); si no, es la raíz de una traza nueva.
    public static Activity? IniciarConsumo(string nombre, Message m, bool propagar)
    {
        ActivityContext padre = default;
        if (propagar && m.MessageAttributes is { Count: > 0 })
        {
            var contexto = Propagators.DefaultTextMapPropagator.Extract(default, m.MessageAttributes,
                (atributos, clave) => atributos.TryGetValue(clave, out var v) ? [v.StringValue] : []);
            padre = contexto.ActivityContext;
        }
        var span = Telemetria.Actividades.StartActivity(nombre, ActivityKind.Consumer, padre);
        span?.SetTag("messaging.system", "aws_sqs");
        span?.SetTag("messaging.message.id", m.MessageId);
        return span;
    }
}
