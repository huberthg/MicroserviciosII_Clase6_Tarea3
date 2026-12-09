namespace NotificationService.Observabilidad;

// Consumo del presupuesto de error de un SLO («burn rate») sobre una ventana deslizante.
//   consumo = tasa de fallas en la ventana / (1 - SLO)
//   1 = al ritmo justo: el presupuesto dura exactamente el periodo del SLO. 14,4 = se acaba en ~2 días de 30.
// Se usa una ventana de varias muestras (no solo los últimos 10 s): con pocos eventos, una sola muestra salta mucho.
public class PresupuestoError(double slo, int muestrasEnVentana = 6)
{
    private readonly Queue<(double Buenos, double Malos)> ventana = new();

    public double Consumir(double buenos, double malos)
    {
        ventana.Enqueue((buenos, malos));
        while (ventana.Count > muestrasEnVentana) ventana.Dequeue();

        double totalMalos = ventana.Sum(m => m.Malos);
        double total = totalMalos + ventana.Sum(m => m.Buenos);
        double tasaFallas = total == 0 ? 0 : totalMalos / total;
        return tasaFallas / (1 - slo);
    }
}
