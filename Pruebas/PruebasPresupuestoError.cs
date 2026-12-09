using NotificationService.Observabilidad;

namespace ECommerceGRPC.Pruebas;

// Tarea 3 · el consumo del presupuesto de error de los SLO de Notificaciones. No necesitan Docker.
public class PruebasPresupuestoError
{
    [Fact]
    public void Sin_eventos_el_consumo_es_cero()
    {
        Assert.Equal(0, new PresupuestoError(0.99).Consumir(0, 0));
    }

    [Fact]
    public void Con_30_por_ciento_de_fallas_y_SLO_de_99_el_consumo_es_30()
    {
        double consumo = new PresupuestoError(0.99).Consumir(buenos: 70, malos: 30);
        Assert.Equal(30, consumo, precision: 6);
    }

    [Fact]
    public void Con_el_ritmo_justo_del_SLO_el_consumo_es_uno()
    {
        double consumo = new PresupuestoError(0.95).Consumir(buenos: 95, malos: 5);
        Assert.Equal(1, consumo, precision: 6);
    }

    [Fact]
    public void La_ventana_olvida_las_muestras_viejas()
    {
        var presupuesto = new PresupuestoError(0.99, muestrasEnVentana: 2);
        presupuesto.Consumir(0, 10);
        presupuesto.Consumir(10, 0);
        double consumo = presupuesto.Consumir(10, 0);
        Assert.Equal(0, consumo, precision: 6);
    }
}
