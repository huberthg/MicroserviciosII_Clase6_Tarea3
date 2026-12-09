using System.Diagnostics;
using System.Text.Json;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OrderService.gRPC.Observabilidad;

namespace OrderService.gRPC.Mensajeria;

// Publica OrderCreated en el tópico SNS «pedidos-creados».
// SNS entrega una copia a CADA cola suscrita (fan-out): pedidos-procesar y pedidos-notificar.
// Pedidos no sabe quién lee ni espera respuesta: por eso se dice que está desacoplado.
public class PublicadorPedidos(
    IAmazonSimpleNotificationService sns,
    IConfiguration config,
    ILogger<PublicadorPedidos> log)
{
    public async Task<string> PublicarAsync(PedidoCreado evento, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(evento);

        // Clase 6 · un span «productor» para la publicación, y el traceparent copiado DENTRO del mensaje.
        using var span = Telemetria.Actividades.StartActivity("SNS publicar pedidos-creados", ActivityKind.Producer);
        span?.SetTag("messaging.system", "aws_sns");
        span?.SetTag("pedido.id", evento.OrderId);
        var atributos = new Dictionary<string, MessageAttributeValue>();
        if (span is not null && PropagacionTraza.Activa(config))
            Propagators.DefaultTextMapPropagator.Inject(new PropagationContext(span.Context, Baggage.Current), atributos,
                (a, clave, valor) => a[clave] = new MessageAttributeValue { DataType = "String", StringValue = valor });

        var resp = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = config["Mensajeria:TopicoPedidos"],   // arn:aws:sns:us-east-1:000000000000:pedidos-creados
            Message = json,
            MessageAttributes = atributos,                    // Clase 6: aquí viaja el traceparent
        }, ct);
        log.LogInformation("OrderCreated publicado: pedido {OrderId}, evento {EventId}, MessageId SNS {MessageId}",
            evento.OrderId, evento.EventId, resp.MessageId);
        return resp.MessageId;
    }
}
