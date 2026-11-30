using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    // Check-in en línea (MOD-07, pantalla 15, RF-035 a RF-037, RT-05).
    // No usa colecciones nuevas: registra el subdocumento checkIn de la asignación.
    [Authorize(Roles = "Superusuario,Administrador,Counter,Pasajero")]
    public class CheckInController : Controller
    {
        private const string Confirmada = "CONFIRMADA";
        private const string CompraPagada = "PAGADA";
        private const string CheckInCompletado = "COMPLETADO";
        private const string CheckInAnulado = "ANULADO";

        // Ventana temporal del check-in (RT-05):
        // se abre 24 horas antes de la salida y se cierra 1 hora antes.
        public const int HorasApertura = 24;
        public const int MinutosCierre = 60;

        private readonly MongoDbContext _context;

        public CheckInController(MongoDbContext context)
        {
            _context = context;
        }

        // =====================================================
        // PERMISOS
        // =====================================================

        private bool PuedeGestionar() =>
            User.IsInRole("Superusuario") ||
            User.IsInRole("Administrador") ||
            User.IsInRole("Counter");

        private string UsuarioActual() =>
            User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        private bool PuedeAccederReserva(Reserva reserva) =>
            PuedeGestionar() ||
            (User.IsInRole("Pasajero") && reserva.UsuarioId == UsuarioActual());

        // =====================================================
        // HORA OPERATIVA (Ecuador)
        // =====================================================

        // Las fechas y horarios de los vuelos están expresados en hora de Ecuador.
        private static DateTime AhoraEcuador()
        {
            foreach (var zona in new[] { "America/Guayaquil", "SA Pacific Standard Time" })
            {
                try
                {
                    var tz = TimeZoneInfo.FindSystemTimeZoneById(zona);
                    return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
                }
                catch (TimeZoneNotFoundException)
                {
                }
                catch (InvalidTimeZoneException)
                {
                }
            }

            return DateTime.Now;
        }

        public static DateTime? SalidaDelVuelo(Vuelo vuelo)
        {
            if (vuelo.Frecuencia == null
                || !TimeSpan.TryParse(vuelo.Frecuencia.HoraSalida,
                    CultureInfo.InvariantCulture, out var hora))
            {
                return null;
            }

            return DateTime.SpecifyKind(
                vuelo.FechaOperacion.Date.Add(hora),
                DateTimeKind.Unspecified);
        }

        // =====================================================
        // ELEGIBILIDAD (RF-035 y RF-037)
        // =====================================================

        private static (bool elegible, string motivo) EvaluarElegibilidad(
            Asignacion asignacion,
            Reserva? reserva,
            bool compraPagada,
            Vuelo? vuelo,
            DateTime ahora)
        {
            if (asignacion.CheckIn?.Estado == CheckInCompletado)
                return (false, "Check-in realizado");

            if (asignacion.Estado != Confirmada)
                return (false, "El asiento no está confirmado");

            if (reserva == null || reserva.Estado != Confirmada)
                return (false, "La reserva no está confirmada");

            if (!compraPagada)
                return (false, "La compra no registra un pago aprobado");

            if (vuelo == null || vuelo.Aeronave == null
                || (vuelo.Estado != "PROGRAMADO" && vuelo.Estado != "CONFIRMADO"))
            {
                return (false, "El vuelo no está habilitado para check-in");
            }

            var salida = SalidaDelVuelo(vuelo);

            if (salida == null)
                return (false, "El vuelo no tiene un horario válido");

            var apertura = salida.Value.AddHours(-HorasApertura);
            var cierre = salida.Value.AddMinutes(-MinutosCierre);

            if (ahora < apertura)
                return (false, $"Disponible desde el {apertura:dd/MM/yyyy} a las {apertura:HH:mm}");

            if (ahora > cierre)
                return (false, "El plazo de check-in ya cerró");

            return (true, $"Disponible hasta las {cierre:HH:mm} del {cierre:dd/MM/yyyy}");
        }

        // Carga reservas, compras pagadas, pasajeros, vuelos y aeronaves de las asignaciones.
        private async Task CargarReferenciasAsync(List<Asignacion> asignaciones)
        {
            var reservaIds = asignaciones.Select(a => a.ReservaId).Distinct().ToList();
            var pasajeroIds = asignaciones.Select(a => a.PasajeroId).Distinct().ToList();
            var vueloIds = asignaciones.Select(a => a.VueloId).Distinct().ToList();

            var reservas = reservaIds.Count == 0
                ? new List<Reserva>()
                : await _context.Reservas
                    .Find(Builders<Reserva>.Filter.In(r => r.Id, reservaIds))
                    .ToListAsync();

            var reservasPagadas = reservaIds.Count == 0
                ? new List<ObjectId>()
                : await _context.Compras
                    .Find(Builders<Compra>.Filter.And(
                        Builders<Compra>.Filter.In(c => c.ReservaId, reservaIds),
                        Builders<Compra>.Filter.Eq(c => c.Estado, CompraPagada)))
                    .Project(c => c.ReservaId)
                    .ToListAsync();

            var pasajeros = pasajeroIds.Count == 0
                ? new List<Pasajero>()
                : await _context.Pasajeros
                    .Find(Builders<Pasajero>.Filter.In(p => p.Id, pasajeroIds))
                    .ToListAsync();

            var vuelos = vueloIds.Count == 0
                ? new List<Vuelo>()
                : await _context.Vuelos
                    .Find(Builders<Vuelo>.Filter.In(v => v.Id, vueloIds))
                    .ToListAsync();

            var aeronaveIds = vuelos
                .Where(v => v.Aeronave != null)
                .Select(v => v.Aeronave!.AeronaveId)
                .Distinct()
                .ToList();

            var aeronaves = aeronaveIds.Count == 0
                ? new List<Aeronave>()
                : await _context.Aeronaves
                    .Find(Builders<Aeronave>.Filter.In(a => a.Id, aeronaveIds))
                    .ToListAsync();

            var reservasRef = reservas.ToDictionary(r => r.Id.ToString());
            var vuelosRef = vuelos.ToDictionary(v => v.Id.ToString());
            var pagadas = reservasPagadas.Select(r => r.ToString()).ToHashSet();
            var ahora = AhoraEcuador();

            var elegibles = new HashSet<string>();
            var motivos = new Dictionary<string, string>();

            foreach (var asignacion in asignaciones)
            {
                reservasRef.TryGetValue(asignacion.ReservaId.ToString(), out var reserva);
                vuelosRef.TryGetValue(asignacion.VueloId.ToString(), out var vuelo);

                var (elegible, motivo) = EvaluarElegibilidad(
                    asignacion,
                    reserva,
                    pagadas.Contains(asignacion.ReservaId.ToString()),
                    vuelo,
                    ahora);

                if (elegible)
                    elegibles.Add(asignacion.Id.ToString());

                motivos[asignacion.Id.ToString()] = motivo;
            }

            ViewBag.ReservasRef = reservasRef;
            ViewBag.VuelosRef = vuelosRef;
            ViewBag.PasajerosRef = pasajeros.ToDictionary(p => p.Id.ToString());
            ViewBag.AeronavesRef = aeronaves.ToDictionary(a => a.Id.ToString());
            ViewBag.Elegibles = elegibles;
            ViewBag.Motivos = motivos;
        }

        // Mismo criterio que el resto del proyecto: último IdSql + 1.
        private async Task<int> SiguienteIdCheckInAsync()
        {
            var checkIns = await _context.Asignaciones
                .Find(a => a.CheckIn != null)
                .Project(a => a.CheckIn)
                .ToListAsync();

            return checkIns
                .Where(c => c != null)
                .Select(c => c!.IdSql)
                .DefaultIfEmpty(0)
                .Max() + 1;
        }

        private async Task<(Asignacion? asignacion, Reserva? reserva)> ObtenerAsignacionAsync(ObjectId id)
        {
            var asignacion = await _context.Asignaciones
                .Find(a => a.Id == id)
                .FirstOrDefaultAsync();

            if (asignacion == null)
                return (null, null);

            var reserva = await _context.Reservas
                .Find(r => r.Id == asignacion.ReservaId)
                .FirstOrDefaultAsync();

            return (asignacion, reserva);
        }

        // =====================================================
        // LISTADO (pantalla 15)
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar, string? ver)
        {
            List<Asignacion> datos;

            if (PuedeGestionar())
            {
                datos = await _context.Asignaciones
                    .Find(a => a.Estado == Confirmada)
                    .ToListAsync();
            }
            else
            {
                string usuarioId = UsuarioActual();

                var reservasPropias = await _context.Reservas
                    .Find(r => r.UsuarioId == usuarioId)
                    .Project(r => r.Id)
                    .ToListAsync();

                datos = reservasPropias.Count == 0
                    ? new List<Asignacion>()
                    : await _context.Asignaciones
                        .Find(Builders<Asignacion>.Filter.And(
                            Builders<Asignacion>.Filter.In(a => a.ReservaId, reservasPropias),
                            Builders<Asignacion>.Filter.Eq(a => a.Estado, Confirmada)))
                        .ToListAsync();
            }

            await CargarReferenciasAsync(datos);

            var vuelos = ViewBag.VuelosRef as Dictionary<string, Vuelo> ?? new Dictionary<string, Vuelo>();
            var pasajeros = ViewBag.PasajerosRef as Dictionary<string, Pasajero> ?? new Dictionary<string, Pasajero>();
            var reservas = ViewBag.ReservasRef as Dictionary<string, Reserva> ?? new Dictionary<string, Reserva>();

            // Por defecto se muestran los vuelos de hoy en adelante.
            bool verTodos = string.Equals(ver, "todos", StringComparison.OrdinalIgnoreCase);
            var hoy = AhoraEcuador().Date;

            if (!verTodos)
            {
                datos = datos.Where(a =>
                    vuelos.TryGetValue(a.VueloId.ToString(), out var v)
                    && v.FechaOperacion.Date >= hoy).ToList();
            }

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(a =>
                    (pasajeros.TryGetValue(a.PasajeroId.ToString(), out var p)
                        && $"{p.Nombres} {p.Apellidos} {p.NumeroDocumento}".Contains(
                            buscar, StringComparison.OrdinalIgnoreCase))
                    || (reservas.TryGetValue(a.ReservaId.ToString(), out var r)
                        && (r.CodigoReserva ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase))
                    || (vuelos.TryGetValue(a.VueloId.ToString(), out var v)
                        && $"{v.Ruta?.Origen?.CodigoIATA} {v.Ruta?.Destino?.CodigoIATA}".Contains(
                            buscar, StringComparison.OrdinalIgnoreCase))
                ).ToList();
            }

            // Orden cronológico por salida del vuelo.
            datos = datos
                .OrderBy(a => vuelos.TryGetValue(a.VueloId.ToString(), out var v)
                    ? SalidaDelVuelo(v) ?? DateTime.MaxValue
                    : DateTime.MaxValue)
                .ThenBy(a => a.NumeroAsiento)
                .ToList();

            ViewBag.Buscar = buscar;
            ViewBag.VerTodos = verTodos;
            return View(datos);
        }

        // =====================================================
        // INICIAR Y CONFIRMAR CHECK-IN
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Iniciar(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var (asignacion, reserva) = await ObtenerAsignacionAsync(oid);

            if (asignacion == null)
                return NotFound();

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            if (asignacion.CheckIn?.Estado == CheckInCompletado)
                return RedirectToAction(nameof(Details), new { id });

            await CargarReferenciasAsync(new List<Asignacion> { asignacion });
            return View(asignacion);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Confirmar(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var (asignacion, reserva) = await ObtenerAsignacionAsync(oid);

            if (asignacion == null)
                return NotFound();

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            // La elegibilidad se vuelve a comprobar en el servidor al confirmar.
            bool compraPagada = await _context.Compras
                .Find(c => c.ReservaId == reserva.Id && c.Estado == CompraPagada)
                .Limit(1)
                .AnyAsync();

            var vuelo = await _context.Vuelos
                .Find(v => v.Id == asignacion.VueloId)
                .FirstOrDefaultAsync();

            var (elegible, motivo) = EvaluarElegibilidad(
                asignacion, reserva, compraPagada, vuelo, AhoraEcuador());

            if (!elegible)
            {
                if (asignacion.CheckIn?.Estado == CheckInCompletado)
                    return RedirectToAction(nameof(Details), new { id });

                TempData["Error"] = $"No se puede realizar el check-in: {motivo}.";
                return RedirectToAction(nameof(Iniciar), new { id });
            }

            try
            {
                var checkIn = new CheckIn
                {
                    IdSql = await SiguienteIdCheckInAsync(),
                    FechaRegistro = DateTime.UtcNow,
                    Estado = CheckInCompletado
                };

                // Evita un check-in duplicado: solo se registra si no existe uno COMPLETADO.
                var filtro = Builders<Asignacion>.Filter.And(
                    Builders<Asignacion>.Filter.Eq(a => a.Id, oid),
                    Builders<Asignacion>.Filter.Eq(a => a.Estado, Confirmada),
                    Builders<Asignacion>.Filter.Or(
                        Builders<Asignacion>.Filter.Eq(a => a.CheckIn, null),
                        Builders<Asignacion>.Filter.Ne(a => a.CheckIn!.Estado, CheckInCompletado)));

                var resultado = await _context.Asignaciones.UpdateOneAsync(
                    filtro,
                    Builders<Asignacion>.Update.Set(a => a.CheckIn, checkIn));

                if (resultado.ModifiedCount == 0)
                {
                    TempData["Mensaje"] = "El check-in ya estaba registrado.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                TempData["Mensaje"] = "Check-in registrado correctamente.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se pudo registrar el check-in. Inténtalo nuevamente.";
                return RedirectToAction(nameof(Iniciar), new { id });
            }
        }

        // =====================================================
        // CONSTANCIA DE CHECK-IN
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var (asignacion, reserva) = await ObtenerAsignacionAsync(oid);

            if (asignacion == null)
                return NotFound();

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            if (asignacion.CheckIn == null)
                return RedirectToAction(nameof(Iniciar), new { id });

            await CargarReferenciasAsync(new List<Asignacion> { asignacion });
            return View(asignacion);
        }

        // =====================================================
        // ANULAR CHECK-IN (asistencia de counter, MOD-09)
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador,Counter")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Anular(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var (asignacion, _) = await ObtenerAsignacionAsync(oid);

            if (asignacion == null)
                return NotFound();

            var vuelo = await _context.Vuelos
                .Find(v => v.Id == asignacion.VueloId)
                .FirstOrDefaultAsync();

            var salida = vuelo == null ? null : SalidaDelVuelo(vuelo);

            if (salida == null || AhoraEcuador() >= salida.Value)
            {
                TempData["Error"] = "No se puede anular el check-in de un vuelo que ya salió.";
                return RedirectToAction(nameof(Details), new { id });
            }

            try
            {
                // Se conserva el registro; solo cambia su estado.
                var resultado = await _context.Asignaciones.UpdateOneAsync(
                    Builders<Asignacion>.Filter.And(
                        Builders<Asignacion>.Filter.Eq(a => a.Id, oid),
                        Builders<Asignacion>.Filter.Eq(a => a.CheckIn!.Estado, CheckInCompletado)),
                    Builders<Asignacion>.Update.Set(a => a.CheckIn!.Estado, CheckInAnulado));

                TempData[resultado.ModifiedCount == 0 ? "Error" : "Mensaje"] =
                    resultado.ModifiedCount == 0
                        ? "El check-in no estaba completado."
                        : "Check-in anulado. El pasajero puede realizarlo nuevamente dentro del plazo.";
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se pudo anular el check-in. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
