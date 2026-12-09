using Microsoft.Extensions.Configuration;
using PaymentService.gRPC.Simulacion;

namespace ECommerceGRPC.Pruebas;

// Clase 5 · Pruebas de Pagos que corre el pipeline pagos.yml antes de construir la imagen.
// No necesitan Docker ni secretos: prueban la lógica del simulador.
public class PruebasPagos
{
    private static SimuladorPagos Simulador(params (string, string)[] valores) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(valores.ToDictionary(v => v.Item1, v => (string?)v.Item2))
            .Build());

    [Fact]
    public void El_mismo_pedido_nunca_se_cobra_dos_veces()
    {
        var s = Simulador();
        var primero = s.Registrar(1001, 2, 25.50m);
        var segundo = s.Registrar(1001, 2, 25.50m);
        Assert.Equal(primero.PagoId, segundo.PagoId);
        Assert.Single(s.Pagos);
    }

    [Fact]
    public void Sin_defectos_simulados_la_version_no_falla()
    {
        var s = Simulador();
        Assert.False(s.SaludRota);
        Assert.DoesNotContain(true, Enumerable.Range(0, 1000).Select(_ => s.FallaAhora()));
    }

    [Fact]
    public void Con_TasaFallas_falla_una_parte_de_las_solicitudes()
    {
        var s = Simulador(("Simulacion:TasaFallas", "0.4"));
        var fallas = Enumerable.Range(0, 1000).Count(_ => s.FallaAhora());
        Assert.InRange(fallas, 300, 500);     // cerca del 40 %
    }
}
