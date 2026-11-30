using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;
using System.Globalization;

namespace MoldeMVC_Core.Controllers
{
    // Itinerarios y tramos (MOD-02, pantalla 18, RF-010 y RF-052).
    // Consulta: usuarios autenticados. Administración: Superusuario y Administrador.
    [Authorize]
    public class ItinerariosController : Controller
    {
        private const string TipoCatalogoEstado = "EstadoItinerario";
        private const string EstadoActivo = "ACTIVO";
        private const string EstadoVueloCancelado = "CANCELADO";
        private const int MaximoTramos = 6;

        private readonly MongoDbContext _context;

        public ItinerariosController(MongoDbContext context)
        {
            _context = context;
        }

        // Carga los vuelos disponibles para armar tramos y los estados del catálogo.
        // Los vuelos cancelados solo se muestran si ya forman parte del itinerario.
        private async Task PrepararListasAsync(List<string>? vuelosSeleccionados = null)
        {
            vuelosSeleccionados ??= new List<string>();

            var vuelos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .SortBy(v => v.FechaOperacion)
                .ToListAsync();

            ViewBag.Vuelos = vuelos
                .Where(v => v.Estado != EstadoVueloCancelado
                    || vuelosSeleccionados.Contains(v.Id.ToString()))
                .OrderBy(v => v.FechaOperacion)
                .ThenBy(v => v.Frecuencia?.HoraSalida)
                .ToList();

            ViewBag.Estados = await _context.Catalogos
                .Find(c => c.Tipo == TipoCatalogoEstado)
                .SortBy(c => c.Codigo)
                .ToListAsync();

            ViewBag.VuelosSeleccionados = vuelosSeleccionados;
        }

        private async Task<int> SiguienteIdItinerarioAsync()
        {
            int ultimo = await _context.Itinerarios
                .Find(Builders<Itinerario>.Filter.Empty)
                .SortByDescending(i => i.IdSql)
                .Project(i => i.IdSql)
                .FirstOrDefaultAsync();

            return ultimo + 1;
        }

        // Los tramos están embebidos: el siguiente IdSql se calcula
        // sobre los tramos de todos los itinerarios.
        private async Task<int> SiguienteIdTramoAsync()
        {
            var tramos = await _context.Itinerarios
                .Find(Builders<Itinerario>.Filter.Empty)
                .Project(i => i.Tramos)
                .ToListAsync();

            int ultimo = tramos
                .Where(t => t != null)
                .SelectMany(t => t)
                .Select(t => t.IdSql)
                .DefaultIfEmpty(0)
                .Max();

            return ultimo + 1;
        }

        private static bool ObtenerIntervalo(
            Vuelo vuelo,
            out DateTime salida,
            out DateTime llegada)
        {
            salida = DateTime.MinValue;
            llegada = DateTime.MinValue;

            if (vuelo.Frecuencia == null
                || !TimeSpan.TryParse(vuelo.Frecuencia.HoraSalida,
                    CultureInfo.InvariantCulture, out var horaSalida)
                || !TimeSpan.TryParse(vuelo.Frecuencia.HoraLlegada,
                    CultureInfo.InvariantCulture, out var horaLlegada))
            {
                return false;
            }

            salida = vuelo.FechaOperacion.Date.Add(horaSalida);
            llegada = vuelo.FechaOperacion.Date.Add(horaLlegada);

            // Llegada después de medianoche.
            if (llegada <= salida)
                llegada = llegada.AddDays(1);

            return true;
        }

        // Valida los vuelos elegidos y los devuelve en el orden de los tramos.
        private async Task<List<Vuelo>> ValidarTramosAsync(List<string> vuelosTramos)
        {
            var vuelosOrdenados = new List<Vuelo>();

            if (vuelosTramos.Count == 0)
            {
                ModelState.AddModelError(
                    "vuelosTramos",
                    "Agrega al menos un tramo al itinerario.");
                return vuelosOrdenados;
            }

            if (vuelosTramos.Count > MaximoTramos)
            {
                ModelState.AddModelError(
                    "vuelosTramos",
                    $"Un itinerario puede tener como máximo {MaximoTramos} tramos.");
                return vuelosOrdenados;
            }

            var ids = new List<ObjectId>();

            foreach (var valor in vuelosTramos)
            {
                if (!ObjectId.TryParse(valor, out var vueloId))
                {
                    ModelState.AddModelError(
                        "vuelosTramos",
                        "Selecciona un vuelo válido en cada tramo.");
                    return vuelosOrdenados;
                }

                ids.Add(vueloId);
            }

            if (ids.Distinct().Count() != ids.Count)
            {
                ModelState.AddModelError(
                    "vuelosTramos",
                    "Un mismo vuelo no puede repetirse en el itinerario.");
                return vuelosOrdenados;
            }

            var vuelos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.In(v => v.Id, ids))
                .ToListAsync();

            foreach (var id in ids)
            {
                var vuelo = vuelos.FirstOrDefault(v => v.Id == id);

                if (vuelo == null)
                {
                    ModelState.AddModelError(
                        "vuelosTramos",
                        "Uno de los vuelos seleccionados ya no existe.");
                    return new List<Vuelo>();
                }

                vuelosOrdenados.Add(vuelo);
            }

            for (int i = 0; i < vuelosOrdenados.Count; i++)
            {
                var actual = vuelosOrdenados[i];
                string tramo = $"tramo {i + 1}";

                if (actual.Estado == EstadoVueloCancelado)
                {
                    ModelState.AddModelError(
                        "vuelosTramos",
                        $"El vuelo del {tramo} está cancelado.");
                }

                if (actual.Ruta?.Origen == null || actual.Ruta.Destino == null)
                {
                    ModelState.AddModelError(
                        "vuelosTramos",
                        $"El vuelo del {tramo} no tiene una ruta válida.");
                    continue;
                }

                if (i == 0)
                    continue;

                var anterior = vuelosOrdenados[i - 1];

                // Continuidad: el destino del tramo anterior es el origen del siguiente.
                if (anterior.Ruta?.Destino != null
                    && anterior.Ruta.Destino.AeropuertoId != actual.Ruta.Origen.AeropuertoId)
                {
                    ModelState.AddModelError(
                        "vuelosTramos",
                        $"El {tramo} debe salir de {anterior.Ruta.Destino.CodigoIATA}, " +
                        $"donde termina el tramo {i}.");
                }

                // Orden cronológico: cada tramo sale después de que llega el anterior.
                if (ObtenerIntervalo(anterior, out _, out var llegadaAnterior)
                    && ObtenerIntervalo(actual, out var salidaActual, out _)
                    && salidaActual < llegadaAnterior)
                {
                    ModelState.AddModelError(
                        "vuelosTramos",
                        $"El {tramo} sale antes de que llegue el tramo {i}.");
                }
            }

            return vuelosOrdenados;
        }

        private async Task ValidarEstadoAsync(Itinerario modelo)
        {
            ModelState.Remove(nameof(Itinerario.Estado));

            modelo.Estado = (modelo.Estado ?? string.Empty).Trim().ToUpperInvariant();

            bool existe = await _context.Catalogos
                .Find(c => c.Tipo == TipoCatalogoEstado && c.Codigo == modelo.Estado)
                .Limit(1)
                .AnyAsync();

            if (!existe)
            {
                ModelState.AddModelError(
                    nameof(Itinerario.Estado),
                    "Selecciona un estado válido para el itinerario.");
            }
        }

        // Nombre sugerido con el mismo formato de los datos iniciales:
        // "Quito – Manta – Quito · 12/10/2026".
        private static string GenerarNombre(List<Vuelo> vuelos)
        {
            var ciudades = new List<string> { vuelos[0].Ruta.Origen.Localidad };
            ciudades.AddRange(vuelos.Select(v => v.Ruta.Destino.Localidad));

            return string.Join(" – ", ciudades)
                + " · " + vuelos[0].FechaOperacion.ToString("dd/MM/yyyy");
        }

        // Referencia comercial "IT-yyyyMMdd" según la fecha del primer tramo.
        // Si ya existe, se agrega un sufijo (-2, -3...).
        private async Task<string> GenerarReferenciaAsync(
            DateTime fechaPrimerTramo,
            Itinerario? original = null)
        {
            string baseReferencia = "IT-" + fechaPrimerTramo.ToString("yyyyMMdd");

            if (original != null
                && (original.Referencia == baseReferencia
                    || original.Referencia.StartsWith(baseReferencia + "-")))
            {
                return original.Referencia;
            }

            for (int sufijo = 1; sufijo < 100; sufijo++)
            {
                string candidata = sufijo == 1
                    ? baseReferencia
                    : $"{baseReferencia}-{sufijo}";

                bool existe = await _context.Itinerarios
                    .Find(i => i.Referencia == candidata)
                    .Limit(1)
                    .AnyAsync();

                if (!existe)
                    return candidata;
            }

            return $"{baseReferencia}-{ObjectId.GenerateNewId().ToString()[^4..].ToUpperInvariant()}";
        }

        private async Task<List<TramoItinerario>> ConstruirTramosAsync(
            List<Vuelo> vuelos,
            Itinerario? original = null)
        {
            int siguienteId = await SiguienteIdTramoAsync();
            var tramos = new List<TramoItinerario>();

            for (int i = 0; i < vuelos.Count; i++)
            {
                // Conserva el IdSql del tramo si el vuelo ya estaba en el itinerario.
                var existente = original?.Tramos?
                    .FirstOrDefault(t => t.VueloId == vuelos[i].Id);

                tramos.Add(new TramoItinerario
                {
                    IdSql = existente?.IdSql ?? siguienteId++,
                    Orden = i + 1,
                    VueloId = vuelos[i].Id
                });
            }

            return tramos;
        }

        private async Task CargarVuelosDeItinerariosAsync(IEnumerable<Itinerario> itinerarios)
        {
            var ids = itinerarios
                .SelectMany(i => i.Tramos ?? new List<TramoItinerario>())
                .Select(t => t.VueloId)
                .Distinct()
                .ToList();

            var vuelos = ids.Count == 0
                ? new List<Vuelo>()
                : await _context.Vuelos
                    .Find(Builders<Vuelo>.Filter.In(v => v.Id, ids))
                    .ToListAsync();

            ViewBag.VuelosItinerario = vuelos.ToDictionary(v => v.Id.ToString());
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            var datos = await _context.Itinerarios
                .Find(Builders<Itinerario>.Filter.Empty)
                .SortByDescending(i => i.Referencia)
                .ToListAsync();

            await CargarVuelosDeItinerariosAsync(datos);

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();
                var vuelos = ViewBag.VuelosItinerario as Dictionary<string, Vuelo>
                    ?? new Dictionary<string, Vuelo>();

                datos = datos.Where(i =>
                    (i.Referencia ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase)
                    || (i.Nombre ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase)
                    || (i.Estado ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase)
                    || (i.Tramos ?? new List<TramoItinerario>()).Any(t =>
                        vuelos.TryGetValue(t.VueloId.ToString(), out var v)
                        && ((v.Ruta?.Origen?.CodigoIATA ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase)
                            || (v.Ruta?.Destino?.CodigoIATA ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase)))
                ).ToList();
            }

            ViewBag.Buscar = buscar;
            return View(datos);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Itinerarios
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            await CargarVuelosDeItinerariosAsync(new[] { dato });
            return View(dato);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await PrepararListasAsync();
            return View(new Itinerario { Estado = EstadoActivo });
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            Itinerario modelo,
            List<string>? vuelosTramos)
        {
            vuelosTramos = (vuelosTramos ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();

            // Datos que se generan en el servidor.
            ModelState.Remove(nameof(Itinerario.Id));
            ModelState.Remove(nameof(Itinerario.Referencia));
            ModelState.Remove(nameof(Itinerario.Nombre));
            ModelState.Remove(nameof(Itinerario.Tramos));

            await ValidarEstadoAsync(modelo);
            var vuelos = await ValidarTramosAsync(vuelosTramos);

            if (!ModelState.IsValid || vuelos.Count == 0)
            {
                await PrepararListasAsync(vuelosTramos);
                return View(modelo);
            }

            try
            {
                modelo.Id = ObjectId.GenerateNewId();
                modelo.IdSql = await SiguienteIdItinerarioAsync();
                modelo.Referencia = await GenerarReferenciaAsync(vuelos[0].FechaOperacion);
                modelo.Nombre = string.IsNullOrWhiteSpace(modelo.Nombre)
                    ? GenerarNombre(vuelos)
                    : modelo.Nombre.Trim();
                modelo.Tramos = await ConstruirTramosAsync(vuelos);

                await _context.Itinerarios.InsertOneAsync(modelo);

                TempData["Mensaje"] = $"Itinerario {modelo.Referencia} creado correctamente.";
                return RedirectToAction(nameof(Details), new { id = modelo.Id.ToString() });
            }
            catch (MongoWriteException ex)
                when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Ya existe un itinerario con la misma referencia. Inténtalo nuevamente.");
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo guardar el itinerario. Inténtalo nuevamente.");
            }

            await PrepararListasAsync(vuelosTramos);
            return View(modelo);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Itinerarios
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            var seleccionados = (dato.Tramos ?? new List<TramoItinerario>())
                .OrderBy(t => t.Orden)
                .Select(t => t.VueloId.ToString())
                .ToList();

            await PrepararListasAsync(seleccionados);
            return View(dato);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            string id,
            Itinerario modelo,
            List<string>? vuelosTramos)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var original = await _context.Itinerarios
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (original == null)
                return NotFound();

            vuelosTramos = (vuelosTramos ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();

            ModelState.Remove(nameof(Itinerario.Id));
            ModelState.Remove(nameof(Itinerario.Referencia));
            ModelState.Remove(nameof(Itinerario.Nombre));
            ModelState.Remove(nameof(Itinerario.Tramos));

            await ValidarEstadoAsync(modelo);
            var vuelos = await ValidarTramosAsync(vuelosTramos);

            // Datos que nunca se reciben del formulario.
            modelo.Id = original.Id;
            modelo.IdSql = original.IdSql;
            modelo.Referencia = original.Referencia;

            if (!ModelState.IsValid || vuelos.Count == 0)
            {
                await PrepararListasAsync(vuelosTramos);
                return View(modelo);
            }

            try
            {
                modelo.Referencia = await GenerarReferenciaAsync(
                    vuelos[0].FechaOperacion, original);
                modelo.Nombre = string.IsNullOrWhiteSpace(modelo.Nombre)
                    ? GenerarNombre(vuelos)
                    : modelo.Nombre.Trim();
                modelo.Tramos = await ConstruirTramosAsync(vuelos, original);

                var resultado = await _context.Itinerarios
                    .ReplaceOneAsync(x => x.Id == objectId, modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Itinerario actualizado correctamente.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (MongoWriteException ex)
                when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Ya existe otro itinerario con la misma referencia.");
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudieron guardar los cambios. Inténtalo nuevamente.");
            }

            await PrepararListasAsync(vuelosTramos);
            return View(modelo);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Itinerarios
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            await CargarVuelosDeItinerariosAsync(new[] { dato });
            return View(dato);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            try
            {
                // Los tramos están embebidos y se eliminan junto con el itinerario.
                // Los vuelos no se modifican.
                var resultado = await _context.Itinerarios
                    .DeleteOneAsync(x => x.Id == objectId);

                if (resultado.DeletedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Itinerario eliminado correctamente.";
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se pudo eliminar el itinerario. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Index));
        }

        // Horario corto (09:00) a partir del formato guardado (09:00:00).
        public static string HoraCorta(string? hora)
        {
            if (string.IsNullOrWhiteSpace(hora))
                return "--:--";

            return hora.Length >= 5 ? hora[..5] : hora;
        }
    }
}
