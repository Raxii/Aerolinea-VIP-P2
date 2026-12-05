using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using MongoDB.Bson;
using MoldeMVC_Core.Controllers;
using MoldeMVC_Core.Models;
using MoldeMVC_Core.Utilitarios.ReglasNegocio;

namespace AerolineaVIP.Pruebas.Unitarias
{
    // Pruebas unitarias conceptuales PU-01 a PU-08 (enunciado, sección 13.3).
    // Verifican de forma aislada las reglas de negocio del servidor, sin base de datos.
    public class PruebasUnitarias
    {
        // ---------- Datos auxiliares ----------
        private static readonly string[] CodigosDp11 = { "1D", "2D", "2I", "3D", "3I", "4D", "4I" };

        private static Aeronave AeronaveValida(int asientos = 7, string estado = "ACTIVA")
        {
            var aeronave = new Aeronave
            {
                Id = ObjectId.GenerateNewId(),
                IdSql = 1,
                Matricula = "AV-01",
                Estado = estado,
                Modelo = new ModeloAeronave { IdSql = 1, Fabricante = "Embraer", Nombre = "Phenom 300E", CapacidadAsientos = asientos }
            };
            for (int i = 0; i < asientos; i++)
            {
                string codigo = i < CodigosDp11.Length ? CodigosDp11[i] : "5D";
                aeronave.Asientos.Add(new AsientoAeronave
                {
                    NumeroAsiento = i + 1,
                    Codigo = codigo,
                    Fila = Math.Min(int.Parse(codigo[..1]), 4),
                    Lado = codigo[1..],
                    Ubicacion = codigo.EndsWith("D") ? "Derecha" : "Izquierda"
                });
            }
            return aeronave;
        }

        private static Vuelo Tramo(string origen, string destino, DateTime fecha, string salida, string llegada)
        {
            return new Vuelo
            {
                Id = ObjectId.GenerateNewId(),
                FechaOperacion = fecha,
                Estado = "PROGRAMADO",
                Ruta = new RutaVuelo
                {
                    RutaId = ObjectId.GenerateNewId(),
                    Origen = new AeropuertoEmbebido { CodigoIATA = origen, Localidad = origen },
                    Destino = new AeropuertoEmbebido { CodigoIATA = destino, Localidad = destino }
                },
                Frecuencia = new FrecuenciaVuelo { IdSql = 1, DiaSemana = 7, HoraSalida = salida, HoraLlegada = llegada },
                Aeronave = new AeronaveVuelo { AeronaveId = ObjectId.GenerateNewId(), CapacidadAsientos = 7 }
            };
        }

        private static List<Vuelo> ItinerarioGalapagos(DateTime domingo) => new()
        {
            Tramo("UIO", "GYE", domingo, "09:00", "10:00"),
            Tramo("GYE", "GPS", domingo, "11:00", "13:00"),
            Tramo("GPS", "GYE", domingo, "15:00", "17:00"),
            Tramo("GYE", "UIO", domingo, "18:00", "19:00")
        };

        private static DateTime ProximoDomingo()
        {
            var d = DateTime.Today.AddDays(1);
            while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(1);
            return d;
        }

        // PU-01 Capacidad de aeronave: una ocupación superior a siete es rechazada.
        [Fact(DisplayName = "PU-01 Capacidad de aeronave: más de 7 asientos se rechaza")]
        public void PU01_CapacidadMayorASiete_SeRechaza()
        {
            var aeronave = AeronaveValida(8);
            var vuelo = Tramo("UIO", "GYE", DateTime.Today.AddDays(1), "09:00", "10:00");
            vuelo.Aeronave!.CapacidadAsientos = 8;

            Assert.False(aeronave.DistribucionAsientosValida());
            Assert.False(ReglasReservas.AeronaveAdmiteReservas(vuelo, aeronave));
            Assert.True(AeronaveValida(7).DistribucionAsientosValida());
        }

        // PU-02 Validación de itinerario: fecha incompatible con el día de operación.
        [Fact(DisplayName = "PU-02 Itinerario: fecha que no es domingo no es un vuelo programado válido")]
        public void PU02_FechaIncompatibleConDiaDeOperacion_NoEsValida()
        {
            var lunes = ProximoDomingo().AddDays(1);
            bool valido = ReglasItinerarios.ValidarGalapagos(ItinerarioGalapagos(lunes), out var motivo);

            Assert.False(valido);
            Assert.False(string.IsNullOrEmpty(motivo));

            var errores = new ModelStateDictionary();
            var sinFecha = Tramo("UIO", "GYE", DateTime.MinValue, "09:00", "10:00");
            ReglasVuelos.ValidarVuelo(sinFecha, new[] { "PROGRAMADO" }, errores);
            Assert.False(errores.IsValid);
        }

        // PU-03 Continuidad de tramos: destino que no coincide con el origen siguiente.
        [Fact(DisplayName = "PU-03 Continuidad de tramos: conexión discontinua se rechaza")]
        public void PU03_TramosDiscontinuos_SeRechazan()
        {
            var tramos = ItinerarioGalapagos(ProximoDomingo());
            tramos[2] = Tramo("UIO", "GYE", ProximoDomingo(), "15:00", "17:00"); // debería salir de GPS

            Assert.False(ReglasItinerarios.ValidarGalapagos(tramos, out _));
            Assert.True(ReglasItinerarios.ValidarGalapagos(ItinerarioGalapagos(ProximoDomingo()), out _));
        }

        // PU-04 Validación de asiento: un asiento inexistente (1I, DP-11) no se acepta.
        [Fact(DisplayName = "PU-04 Asiento no válido (1I) no se acepta")]
        public void PU04_AsientoNoValido_NoSeAcepta()
        {
            var aeronave = AeronaveValida(7);
            aeronave.Asientos[0].Codigo = "1I";
            aeronave.Asientos[0].Lado = "I";

            Assert.False(aeronave.DistribucionAsientosValida());
        }

        // PU-05 Estado de reserva: transición no permitida (check-in con reserva pendiente).
        [Fact(DisplayName = "PU-05 Estado de reserva: transición no permitida mantiene consistencia")]
        public void PU05_TransicionNoPermitida_EstadoConsistente()
        {
            var asignacion = new Asignacion { Estado = "CONFIRMADA" };
            var reserva = new Reserva { Estado = "PENDIENTE" };
            var vuelo = Tramo("UIO", "GYE", DateTime.Today.AddDays(1), "09:00", "10:00");

            var (elegible, motivo) = ReglasCheckIn.EvaluarElegibilidad(asignacion, reserva, true, vuelo,
                vuelo.FechaOperacion.AddHours(5));

            Assert.False(elegible);
            Assert.Contains("reserva", motivo, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("PENDIENTE", reserva.Estado);
        }

        // PU-06 Estado de pago: un pago rechazado no se presenta como pagado.
        [Fact(DisplayName = "PU-06 Pago rechazado no se considera pagado")]
        public void PU06_PagoRechazado_NoEsPagado()
        {
            var asignacion = new Asignacion { Estado = "CONFIRMADA" };
            var reserva = new Reserva { Estado = "CONFIRMADA" };
            var vuelo = Tramo("UIO", "GYE", DateTime.Today.AddDays(1), "09:00", "10:00");

            var (elegible, motivo) = ReglasCheckIn.EvaluarElegibilidad(asignacion, reserva, false, vuelo,
                vuelo.FechaOperacion.AddHours(5));

            Assert.False(elegible);
            Assert.Contains("pago", motivo, StringComparison.OrdinalIgnoreCase);
        }

        // PU-07 Permisos: acciones administrativas no admiten al rol Pasajero.
        [Fact(DisplayName = "PU-07 Permisos: acción fuera del rol es denegada")]
        public void PU07_AccionFueraDelRol_Denegada()
        {
            string RolesDe(Type t) => t.GetCustomAttribute<AuthorizeAttribute>()?.Roles ?? string.Empty;

            Assert.DoesNotContain("Pasajero", RolesDe(typeof(ReportesController)));
            Assert.DoesNotContain("Counter", RolesDe(typeof(ReportesController)));

            var crearAeronave = typeof(AeronavesController).GetMethods()
                .Where(m => m.Name == "Create")
                .Select(m => m.GetCustomAttribute<AuthorizeAttribute>()?.Roles ?? string.Empty);
            Assert.All(crearAeronave, roles => Assert.DoesNotContain("Pasajero", roles));
        }

        // PU-08 Validación de datos: campos obligatorios ausentes se informan.
        [Fact(DisplayName = "PU-08 Campos obligatorios ausentes informan error")]
        public void PU08_CamposObligatoriosAusentes_InformanError()
        {
            var errores = new ModelStateDictionary();
            ReglasAeronaves.ValidarAeronave(new Aeronave { Matricula = "", Estado = "", IdSql = 0 }, errores);

            Assert.False(errores.IsValid);
            Assert.True(errores.ContainsKey(nameof(Aeronave.Matricula)));

            var erroresRuta = new ModelStateDictionary();
            ReglasRutas.ValidarFrecuencias(new List<FrecuenciaRuta>(), true, erroresRuta);
            Assert.False(erroresRuta.IsValid);
        }
    }
}
