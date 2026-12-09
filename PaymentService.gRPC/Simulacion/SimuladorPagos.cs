using System.Collections.Concurrent;

namespace PaymentService.gRPC.Simulacion;

// Pagos en memoria (se pierden si el contenedor se reinicia) y la simulación de rechazos.
//   TasaRechazo = 0   → todo pago sale bien.
//   TasaRechazo = 1   → todo pago se rechaza.
//   TasaRechazo = 0.5 → la mitad, al azar: «servicio simulado que falla aleatoriamente».
// Clase 5 · defectos simulados de una versión nueva (los pone el despliegue con variables de entorno):
//   SaludRota  = true → /health responde 503: la versión no arranca bien.
//   TasaFallas = 0.4  → el 40 % de las solicitudes falla con un error del servidor, aunque /health diga «ok».
public class SimuladorPagos(IConfiguration config)
{
    private readonly ConcurrentDictionary<int, Pago> _porPedido = new();
    private int _ultimoPago = 5000;

    public double TasaRechazo { get; set; } = config.GetValue<double>("Simulacion:TasaRechazo");

    public bool SaludRota { get; } = config.GetValue<bool>("Simulacion:SaludRota");

    public double TasaFallas { get; } = config.GetValue<double>("Simulacion:TasaFallas");

    public IEnumerable<Pago> Pagos => _porPedido.Values.OrderBy(p => p.PagoId);

    public Pago? Buscar(int pedidoId) => _porPedido.GetValueOrDefault(pedidoId);

    public bool Rechazar() => Random.Shared.NextDouble() < TasaRechazo;

    public bool FallaAhora() => TasaFallas > 0 && Random.Shared.NextDouble() < TasaFallas;

    public Pago Registrar(int pedidoId, int usuarioId, decimal monto) =>
        _porPedido.GetOrAdd(pedidoId, _ => new Pago(Interlocked.Increment(ref _ultimoPago), pedidoId, usuarioId, monto, DateTime.UtcNow));
}

public record Pago(int PagoId, int PedidoId, int UsuarioId, decimal Monto, DateTime CobradoEl);
