using MongoDB.Bson;
using MoldeMVC_Core.Models;
using MoldeMVC_Core.Utilitarios.ReglasNegocio;

namespace AerolineaVIP.Pruebas.Unitarias
{
    // Pruebas complementarias de las políticas DP-04, DP-05 y DP-08 (cálculos del servidor).
    public class PruebasPoliticasDP
    {
        private static Asignacion Tramo(ObjectId pasajero, double importe) =>
            new() { PasajeroId = pasajero, ImporteTramo = importe, Estado = "PENDIENTE" };

        [Theory(DisplayName = "DP-04 Tarifa académica por ruta (USD 450 / 650)")]
        [InlineData("UIO", "GYE", 450)]
        [InlineData("GYE", "UIO", 450)]
        [InlineData("UIO", "MEC", 450)]
        [InlineData("MEC", "UIO", 450)]
        [InlineData("GYE", "GPS", 650)]
        [InlineData("GPS", "GYE", 650)]
        public void DP04_TarifaPorRuta(string origen, string destino, double esperado)
        {
            Assert.Equal(esperado, ReglasCompras.TarifaAcademica(origen, destino, 0));
        }

        [Fact(DisplayName = "DP-04/05 Un pasajero: sin descuento y cargo 15 %")]
        public void DP05_UnPasajero_SinDescuento()
        {
            var (subtotal, descuento, cargo, total) =
                ReglasCompras.CalcularImportes(new[] { Tramo(ObjectId.GenerateNewId(), 450) });

            Assert.Equal(450, subtotal);
            Assert.Equal(0, descuento);
            Assert.Equal(67.5, cargo);
            Assert.Equal(517.5, total);
        }

        [Fact(DisplayName = "DP-04/05 Tres pasajeros: descuento 5 % una sola vez y cargo 15 %")]
        public void DP05_TresPasajeros_ConDescuento()
        {
            var asignaciones = Enumerable.Range(0, 3).Select(_ => Tramo(ObjectId.GenerateNewId(), 450)).ToList();
            var (subtotal, descuento, cargo, total) = ReglasCompras.CalcularImportes(asignaciones);

            Assert.Equal(1350, subtotal);
            Assert.Equal(67.5, descuento);
            Assert.Equal(192.38, cargo);
            Assert.Equal(1474.88, total);
        }

        [Fact(DisplayName = "DP-08 Reintegro simulado: 90 % con 24 h o más, 0 % con menos")]
        public void DP08_ReintegroSimulado()
        {
            var ahora = new DateTime(2026, 12, 5, 10, 0, 0);
            Assert.Equal(405, ReglasCompras.ReintegroSimulado(450, ahora.AddHours(30), ahora));
            Assert.Equal(0, ReglasCompras.ReintegroSimulado(450, ahora.AddHours(5), ahora));
            Assert.Equal(0, ReglasCompras.ReintegroSimulado(450, ahora.AddHours(-1), ahora));
        }
    }
}
