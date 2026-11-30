using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    // Página de inicio pública (pantalla 1) con búsqueda de vuelos (pantalla 5).
    // El buscador envía el vuelo elegido y la cantidad de pasajeros a Reservas/Create,
    // donde continúa la selección de asientos y pasajeros (pantallas 7 a 10).
    public class HomeController : Controller
    {
        private readonly MongoDbContext _context;

        public HomeController(MongoDbContext context)
        {
            _context = context;
        }

        // Vuelos que pueden reservarse: programados o confirmados, con aeronave
        // y desde hoy en adelante (mismo criterio que Reservas).
        private async Task<List<Vuelo>> ObtenerVuelosReservablesAsync()
        {
            var vuelos = await _context.Vuelos
                .Find(v => (v.Estado == "PROGRAMADO" || v.Estado == "CONFIRMADO")
                    && v.Aeronave != null)
                .SortBy(v => v.FechaOperacion)
                .ToListAsync();

            var hoy = DateTime.UtcNow.Date;
            return vuelos.Where(v => v.FechaOperacion.Date >= hoy).ToList();
        }

        // Asientos ocupados por vuelo, según los estados del catálogo que ocupan inventario.
        // Las reservas pendientes ya vencidas no cuentan. Solo lectura: no modifica datos.
        private async Task<Dictionary<string, int>> ContarOcupadosAsync(List<Vuelo> vuelos)
        {
            var resultado = vuelos.ToDictionary(v => v.Id.ToString(), _ => 0);

            if (vuelos.Count == 0)
                return resultado;

            var estadosQueOcupan = await _context.Catalogos
                .Find(c => c.Tipo == "EstadoAsignacion" && c.OcupaInventario == true)
                .Project(c => c.Codigo)
                .ToListAsync();

            var vueloIds = vuelos.Select(v => v.Id).ToList();

            var asignaciones = await _context.Asignaciones
                .Find(Builders<Asignacion>.Filter.And(
                    Builders<Asignacion>.Filter.In(a => a.VueloId, vueloIds),
                    Builders<Asignacion>.Filter.In(a => a.Estado, estadosQueOcupan)))
                .ToListAsync();

            var reservasPendientes = asignaciones
                .Where(a => a.Estado == "PENDIENTE")
                .Select(a => a.ReservaId)
                .Distinct()
                .ToList();

            var reservasVencidas = reservasPendientes.Count == 0
                ? new HashSet<string>()
                : (await _context.Reservas
                    .Find(Builders<Reserva>.Filter.In(r => r.Id, reservasPendientes))
                    .ToListAsync())
                    .Where(r => r.Estado != "PENDIENTE"
                        || (r.FechaExpiracion.HasValue && r.FechaExpiracion.Value <= DateTime.UtcNow))
                    .Select(r => r.Id.ToString())
                    .ToHashSet();

            foreach (var grupo in asignaciones
                .Where(a => a.Estado != "PENDIENTE" || !reservasVencidas.Contains(a.ReservaId.ToString()))
                .GroupBy(a => a.VueloId.ToString()))
            {
                resultado[grupo.Key] = grupo.Select(a => a.NumeroAsiento).Distinct().Count();
            }

            return resultado;
        }

        private static string HoraCorta(string? hora) =>
            string.IsNullOrWhiteSpace(hora) ? "--:--" : (hora.Length >= 5 ? hora[..5] : hora);

        // =====================================================
        // INICIO (pantallas 1 y 5)
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            // Todos los aeropuertos registrados: se muestran en tarjetas con su imagen.
            var todosLosAeropuertos = await _context.Aeropuertos
                .Find(Builders<Aeropuerto>.Filter.Empty)
                .SortBy(a => a.Localidad)
                .ToListAsync();

            // Solo los activos se ofrecen como origen y destino en el buscador.
            var aeropuertos = todosLosAeropuertos.Where(a => a.Activo).ToList();

            var rutas = await _context.Rutas
                .Find(r => r.Activa)
                .ToListAsync();

            var vuelos = await ObtenerVuelosReservablesAsync();
            var ocupados = await ContarOcupadosAsync(vuelos);

            // Datos del buscador para filtrar vuelos en el navegador.
            // Se identifican por código IATA y fecha; el identificador del vuelo
            // solo se usa para abrir Reservas/Create con el vuelo preseleccionado.
            var vuelosBusqueda = vuelos.Select(v => new
            {
                id = v.Id.ToString(),
                origen = v.Ruta?.Origen?.CodigoIATA ?? string.Empty,
                destino = v.Ruta?.Destino?.CodigoIATA ?? string.Empty,
                fecha = v.FechaOperacion.ToString("yyyy-MM-dd"),
                salida = HoraCorta(v.Frecuencia?.HoraSalida),
                llegada = HoraCorta(v.Frecuencia?.HoraLlegada),
                aeronave = v.Aeronave?.Matricula ?? string.Empty,
                tarifa = v.Ruta?.TarifaReferencial ?? 0,
                disponibles = Math.Max(0, (v.Aeronave?.CapacidadAsientos ?? 0)
                    - (ocupados.TryGetValue(v.Id.ToString(), out var n) ? n : 0))
            });

            ViewBag.Aeropuertos = aeropuertos;
            ViewBag.TodosLosAeropuertos = todosLosAeropuertos;
            ViewBag.TarifaDesde = rutas
                .Where(r => r.Destino != null)
                .GroupBy(r => r.Destino.CodigoIATA)
                .ToDictionary(g => g.Key, g => g.Min(r => r.TarifaReferencial));
            ViewBag.VuelosDisponibles = vuelos.Count;
            ViewBag.Rutas = string.Join(",", rutas
                .Select(r => $"{r.Origen?.CodigoIATA}-{r.Destino?.CodigoIATA}"));
            ViewBag.VuelosJson = JsonSerializer.Serialize(
                vuelosBusqueda, new JsonSerializerOptions(JsonSerializerDefaults.Web));

            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            ViewBag.RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
            return View();
        }
    }
}
