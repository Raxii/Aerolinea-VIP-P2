using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;
using System.Text.RegularExpressions;

namespace MoldeMVC_Core.Controllers
{
    // Gestión de pasajeros (MOD-04, pantallas 9 y 20).
    // Consultan, registran y actualizan: Superusuario, Administrador y Counter.
    // Solo Superusuario y Administrador pueden eliminar.
    [Authorize(Roles = "Superusuario,Administrador,Counter")]
    public class PasajerosController : Controller
    {
        private const string TipoCatalogoDocumento = "TipoDocumentoIdentidad";
        private const string DocumentoCedula = "CEDULA";
        private const string DocumentoPasaporte = "PASAPORTE";

        private readonly MongoDbContext _context;

        public PasajerosController(MongoDbContext context)
        {
            _context = context;
        }

        // Carga los tipos de documento que ya existen en la colección catalogos.
        private async Task PrepararListasAsync()
        {
            ViewBag.TiposDocumento = await _context.Catalogos
                .Find(c => c.Tipo == TipoCatalogoDocumento)
                .SortBy(c => c.Descripcion)
                .ToListAsync();
        }

        // Mismo criterio que Reservas: último IdSql + 1, sin contadores ni colecciones nuevas.
        private async Task<int> SiguienteIdPasajeroAsync()
        {
            int ultimo = await _context.Pasajeros
                .Find(Builders<Pasajero>.Filter.Empty)
                .SortByDescending(p => p.IdSql)
                .Project(p => p.IdSql)
                .FirstOrDefaultAsync();

            return ultimo + 1;
        }

        private static void Normalizar(Pasajero modelo)
        {
            modelo.TipoDocumento ??= new TipoDocumentoPasajero();
            modelo.TipoDocumento.Codigo =
                (modelo.TipoDocumento.Codigo ?? string.Empty).Trim().ToUpperInvariant();

            modelo.NumeroDocumento =
                (modelo.NumeroDocumento ?? string.Empty).Trim().ToUpperInvariant();
            modelo.Nombres = (modelo.Nombres ?? string.Empty).Trim();
            modelo.Apellidos = (modelo.Apellidos ?? string.Empty).Trim();

            modelo.Correo = string.IsNullOrWhiteSpace(modelo.Correo)
                ? null
                : modelo.Correo.Trim().ToLowerInvariant();

            modelo.Telefono = string.IsNullOrWhiteSpace(modelo.Telefono)
                ? null
                : modelo.Telefono.Trim();

            // Se guarda a medianoche UTC, igual que los datos iniciales del script.
            if (modelo.FechaNacimiento.HasValue)
            {
                modelo.FechaNacimiento = DateTime.SpecifyKind(
                    modelo.FechaNacimiento.Value.Date,
                    DateTimeKind.Utc);
            }
        }

        private async Task ValidarPasajeroAsync(
            Pasajero modelo,
            ObjectId? pasajeroActualId = null)
        {
            // Datos que no llegan desde el formulario.
            ModelState.Remove(nameof(Pasajero.Id));
            ModelState.Remove("TipoDocumento.Descripcion");

            // Se reemplaza el mensaje implícito ("The Codigo field is required")
            // por la validación contra el catálogo.
            ModelState.Remove("TipoDocumento.Codigo");

            var tipo = await _context.Catalogos
                .Find(c => c.Tipo == TipoCatalogoDocumento
                    && c.Codigo == modelo.TipoDocumento.Codigo)
                .FirstOrDefaultAsync();

            if (tipo == null)
            {
                ModelState.AddModelError(
                    "TipoDocumento.Codigo",
                    "Selecciona un tipo de documento válido.");
            }
            else
            {
                // La descripción se copia del catálogo, no del formulario.
                modelo.TipoDocumento.Descripcion = tipo.Descripcion;
            }

            if (!string.IsNullOrWhiteSpace(modelo.NumeroDocumento))
            {
                if (modelo.TipoDocumento.Codigo == DocumentoCedula
                    && !Regex.IsMatch(modelo.NumeroDocumento, @"^\d{10}$"))
                {
                    ModelState.AddModelError(
                        nameof(Pasajero.NumeroDocumento),
                        "La cédula debe tener exactamente 10 dígitos.");
                }

                if (modelo.TipoDocumento.Codigo == DocumentoPasaporte
                    && !Regex.IsMatch(modelo.NumeroDocumento, @"^[A-Z0-9]{5,20}$"))
                {
                    ModelState.AddModelError(
                        nameof(Pasajero.NumeroDocumento),
                        "El pasaporte debe tener entre 5 y 20 letras o números, sin espacios.");
                }
            }

            if (modelo.FechaNacimiento.HasValue)
            {
                if (modelo.FechaNacimiento.Value.Date > DateTime.UtcNow.Date)
                {
                    ModelState.AddModelError(
                        nameof(Pasajero.FechaNacimiento),
                        "La fecha de nacimiento no puede ser futura.");
                }
                else if (modelo.FechaNacimiento.Value.Year < 1900)
                {
                    ModelState.AddModelError(
                        nameof(Pasajero.FechaNacimiento),
                        "Ingresa una fecha de nacimiento válida.");
                }
            }

            // Un mismo documento no puede pertenecer a dos pasajeros.
            if (tipo != null && !string.IsNullOrWhiteSpace(modelo.NumeroDocumento))
            {
                var filtro = Builders<Pasajero>.Filter.And(
                    Builders<Pasajero>.Filter.Eq(
                        p => p.TipoDocumento.Codigo, modelo.TipoDocumento.Codigo),
                    Builders<Pasajero>.Filter.Eq(
                        p => p.NumeroDocumento, modelo.NumeroDocumento));

                if (pasajeroActualId.HasValue)
                {
                    filtro &= Builders<Pasajero>.Filter.Ne(
                        p => p.Id, pasajeroActualId.Value);
                }

                bool duplicado = await _context.Pasajeros
                    .Find(filtro)
                    .Limit(1)
                    .AnyAsync();

                if (duplicado)
                {
                    ModelState.AddModelError(
                        nameof(Pasajero.NumeroDocumento),
                        "Ya existe un pasajero registrado con este documento.");
                }
            }
        }

        // Historial de viajes del pasajero: asignaciones con su reserva, vuelo y aeronave.
        private async Task CargarHistorialAsync(ObjectId pasajeroId)
        {
            var asignaciones = await _context.Asignaciones
                .Find(a => a.PasajeroId == pasajeroId)
                .SortByDescending(a => a.FechaAsignacion)
                .ToListAsync();

            var vueloIds = asignaciones.Select(a => a.VueloId).Distinct().ToList();
            var reservaIds = asignaciones.Select(a => a.ReservaId).Distinct().ToList();

            var vuelos = vueloIds.Count == 0
                ? new List<Vuelo>()
                : await _context.Vuelos
                    .Find(Builders<Vuelo>.Filter.In(v => v.Id, vueloIds))
                    .ToListAsync();

            var reservas = reservaIds.Count == 0
                ? new List<Reserva>()
                : await _context.Reservas
                    .Find(Builders<Reserva>.Filter.In(r => r.Id, reservaIds))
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

            ViewBag.Asignaciones = asignaciones;
            ViewBag.Vuelos = vuelos.ToDictionary(v => v.Id.ToString());
            ViewBag.Reservas = reservas.ToDictionary(r => r.Id.ToString());
            ViewBag.Aeronaves = aeronaves.ToDictionary(a => a.Id.ToString());
        }

        private async Task<bool> TieneAsignacionesAsync(ObjectId pasajeroId)
        {
            return await _context.Asignaciones
                .Find(a => a.PasajeroId == pasajeroId)
                .Limit(1)
                .AnyAsync();
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            var datos = await _context.Pasajeros
                .Find(Builders<Pasajero>.Filter.Empty)
                .SortBy(p => p.Apellidos)
                .ThenBy(p => p.Nombres)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(p =>
                    p.ObtenerNombreCompleto().Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || $"{p.Apellidos} {p.Nombres}".Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || (p.NumeroDocumento ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || (p.Correo ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || (p.TipoDocumento?.Descripcion ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                ).ToList();
            }

            // Cantidad de asientos asignados por pasajero (historial de viajes).
            var pasajerosConViaje = await _context.Asignaciones
                .Find(Builders<Asignacion>.Filter.Empty)
                .Project(a => a.PasajeroId)
                .ToListAsync();

            ViewBag.ViajesPorPasajero = pasajerosConViaje
                .GroupBy(x => x.ToString())
                .ToDictionary(g => g.Key, g => g.Count());

            ViewBag.Buscar = buscar;
            return View(datos);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Pasajeros
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            await CargarHistorialAsync(dato.Id);
            return View(dato);
        }

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await PrepararListasAsync();
            return View(new Pasajero { TipoDocumento = new TipoDocumentoPasajero() });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Pasajero modelo)
        {
            Normalizar(modelo);
            await ValidarPasajeroAsync(modelo);

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync();
                return View(modelo);
            }

            try
            {
                modelo.Id = ObjectId.GenerateNewId();
                modelo.IdSql = await SiguienteIdPasajeroAsync();
                modelo.FechaRegistro = DateTime.UtcNow;

                await _context.Pasajeros.InsertOneAsync(modelo);

                TempData["Mensaje"] =
                    $"Pasajero {modelo.ObtenerNombreCompleto()} registrado correctamente.";
                return RedirectToAction(nameof(Details), new { id = modelo.Id.ToString() });
            }
            catch (MongoWriteException ex)
                when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Ya existe un pasajero con este documento. Revisa los datos e inténtalo nuevamente.");
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo registrar el pasajero. Inténtalo nuevamente.");
            }

            await PrepararListasAsync();
            return View(modelo);
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Pasajeros
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            dato.TipoDocumento ??= new TipoDocumentoPasajero();

            await PrepararListasAsync();
            return View(dato);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, Pasajero modelo)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var original = await _context.Pasajeros
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (original == null)
                return NotFound();

            Normalizar(modelo);
            await ValidarPasajeroAsync(modelo, objectId);

            // Datos que nunca se reciben del formulario.
            modelo.Id = original.Id;
            modelo.IdSql = original.IdSql;
            modelo.FechaRegistro = original.FechaRegistro;

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync();
                return View(modelo);
            }

            try
            {
                var resultado = await _context.Pasajeros
                    .ReplaceOneAsync(x => x.Id == objectId, modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Datos del pasajero actualizados correctamente.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (MongoWriteException ex)
                when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Ya existe otro pasajero con este documento.");
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudieron guardar los cambios. Inténtalo nuevamente.");
            }

            await PrepararListasAsync();
            return View(modelo);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Pasajeros
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            ViewBag.TieneAsignaciones = await TieneAsignacionesAsync(dato.Id);
            return View(dato);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            // Integridad referencial: no se elimina un pasajero con asientos asignados.
            if (await TieneAsignacionesAsync(objectId))
            {
                TempData["Error"] =
                    "No se puede eliminar el pasajero porque tiene reservas o asientos asignados.";
                return RedirectToAction(nameof(Details), new { id });
            }

            try
            {
                var resultado = await _context.Pasajeros
                    .DeleteOneAsync(x => x.Id == objectId);

                if (resultado.DeletedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Pasajero eliminado correctamente.";
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se pudo eliminar el pasajero. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Index));
        }
    }
}
