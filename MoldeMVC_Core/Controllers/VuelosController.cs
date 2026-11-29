using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize]
    public class VuelosController : Controller
    {
        private readonly MongoDbContext _context;

        public VuelosController(MongoDbContext context)
        {
            _context = context;
        }

        // =====================================================
        // CARGAR LISTAS PARA LAS VISTAS
        // =====================================================

        private async Task PrepararListasAsync(
            string? rutaId = null,
            string? aeronaveId = null,
            string? frecuenciaId = null)
        {
            ViewBag.Rutas = await _context.Rutas
                .Find(x => x.Activa)
                .SortBy(x => x.IdSql)
                .ToListAsync();

            ViewBag.Aeronaves = await _context.Aeronaves
                .Find(x => true)
                .SortBy(x => x.Matricula)
                .ToListAsync();

            Ruta? ruta = null;

            if (ObjectId.TryParse(rutaId, out var rid))
            {
                ruta = await _context.Rutas
                    .Find(x => x.Id == rid)
                    .FirstOrDefaultAsync();
            }

            ViewBag.Frecuencias = ruta?.Frecuencias?
                .Where(x => x.Activa)
                .ToList() ?? new List<FrecuenciaRuta>();

            ViewBag.RutaSeleccionada = rutaId;
            ViewBag.AeronaveSeleccionada = aeronaveId;
            ViewBag.FrecuenciaSeleccionada = frecuenciaId;
        }

        // =====================================================
        // VALIDAR Y CONSTRUIR SUBDOCUMENTOS
        // =====================================================

        private async Task<bool> AsignarDatosAsync(
            Vuelo modelo,
            string? rutaId,
            string? frecuenciaId,
            string? aeronaveId)
        {
            bool correcto = true;

            // ---------------------------------------------
            // RUTA
            // ---------------------------------------------

            if (!ObjectId.TryParse(rutaId, out var idRuta))
            {
                ModelState.AddModelError(
                    "rutaId",
                    "Seleccione una ruta válida.");

                correcto = false;
            }
            else
            {
                var ruta = await _context.Rutas
                    .Find(x => x.Id == idRuta)
                    .FirstOrDefaultAsync();

                if (ruta == null || !ruta.Activa)
                {
                    ModelState.AddModelError(
                        "rutaId",
                        "La ruta seleccionada no existe o está inactiva.");

                    correcto = false;
                }
                else
                {
                    modelo.Ruta = new RutaVuelo
                    {
                        RutaId = ruta.Id,
                        TarifaReferencial = ruta.TarifaReferencial,
                        Origen = new AeropuertoEmbebido
                        {
                            AeropuertoId = ruta.Origen.AeropuertoId,
                            CodigoIATA = ruta.Origen.CodigoIATA,
                            Nombre = ruta.Origen.Nombre,
                            Localidad = ruta.Origen.Localidad
                        },
                        Destino = new AeropuertoEmbebido
                        {
                            AeropuertoId = ruta.Destino.AeropuertoId,
                            CodigoIATA = ruta.Destino.CodigoIATA,
                            Nombre = ruta.Destino.Nombre,
                            Localidad = ruta.Destino.Localidad
                        }
                    };

                    // -------------------------------------
                    // FRECUENCIA
                    // -------------------------------------

                    if (!int.TryParse(frecuenciaId, out int idFrecuencia))
                    {
                        ModelState.AddModelError(
                            "frecuenciaId",
                            "Seleccione una frecuencia válida.");

                        correcto = false;
                    }
                    else
                    {
                        var frecuencia = ruta.Frecuencias?
                            .FirstOrDefault(x =>
                                x.IdSql == idFrecuencia && x.Activa);

                        if (frecuencia == null)
                        {
                            ModelState.AddModelError(
                                "frecuenciaId",
                                "La frecuencia no pertenece a la ruta o está inactiva.");

                            correcto = false;
                        }
                        else
                        {
                            modelo.Frecuencia = new FrecuenciaVuelo
                            {
                                IdSql = frecuencia.IdSql,
                                DiaSemana = frecuencia.DiaSemana,
                                HoraSalida = frecuencia.HoraSalida,
                                HoraLlegada = frecuencia.HoraLlegada
                            };

                            if (modelo.FechaOperacion != DateTime.MinValue)
                            {
                                int diaOperacion =
                                    ((int)modelo.FechaOperacion.DayOfWeek + 6) % 7 + 1;

                                if (diaOperacion != frecuencia.DiaSemana)
                                {
                                    ModelState.AddModelError(
                                        nameof(modelo.FechaOperacion),
                                        "La fecha seleccionada no coincide con el día de operación de la frecuencia.");

                                    correcto = false;
                                }
                            }
                        }
                    }
                }
            }

            // ---------------------------------------------
            // AERONAVE
            // ---------------------------------------------

            if (string.IsNullOrWhiteSpace(aeronaveId))
            {
                modelo.Aeronave = null;
            }
            else if (!ObjectId.TryParse(aeronaveId, out var idAeronave))
            {
                ModelState.AddModelError(
                    "aeronaveId",
                    "Seleccione una aeronave válida.");

                correcto = false;
            }
            else
            {
                var aeronave = await _context.Aeronaves
                    .Find(x => x.Id == idAeronave)
                    .FirstOrDefaultAsync();

                if (aeronave == null)
                {
                    ModelState.AddModelError(
                        "aeronaveId",
                        "La aeronave seleccionada no existe.");

                    correcto = false;
                }
                else
                {
                    // Máximo siete asientos
                    if (aeronave.Modelo == null ||
                        aeronave.Modelo.CapacidadAsientos < 1 ||
                        aeronave.Modelo.CapacidadAsientos > 7 ||
                        aeronave.Asientos == null ||
                        aeronave.Asientos.Count > 7 ||
                        aeronave.Asientos.Count > aeronave.Modelo.CapacidadAsientos)
                    {
                        ModelState.AddModelError(
                            "aeronaveId",
                            "La configuración de asientos de la aeronave no es válida.");

                        correcto = false;
                    }

                    modelo.Aeronave = new AeronaveVuelo
                    {
                        AeronaveId = aeronave.Id,
                        Matricula = aeronave.Matricula,
                        Modelo = aeronave.Modelo?.Nombre ?? "",
                        Fabricante = aeronave.Modelo?.Fabricante ?? "",
                        CapacidadAsientos =
                            aeronave.Modelo?.CapacidadAsientos ?? 0
                    };
                }
            }

            return correcto;
        }

        // =====================================================
        // VALIDACIONES DEL VUELO
        // =====================================================

        private void ValidarVuelo(Vuelo modelo)
        {
            if (modelo.IdSql <= 0)
            {
                ModelState.AddModelError(
                    nameof(modelo.IdSql),
                    "El código del vuelo debe ser mayor que cero.");
            }

            if (modelo.FechaOperacion == DateTime.MinValue)
            {
                ModelState.AddModelError(
                    nameof(modelo.FechaOperacion),
                    "Ingrese una fecha de operación válida.");
            }

            if (string.IsNullOrWhiteSpace(modelo.Estado))
            {
                ModelState.AddModelError(
                    nameof(modelo.Estado),
                    "Seleccione el estado del vuelo.");
            }

            if (modelo.Ruta == null ||
                modelo.Ruta.RutaId == ObjectId.Empty)
            {
                ModelState.AddModelError(
                    "rutaId",
                    "Seleccione una ruta.");
            }

            if (modelo.Frecuencia == null ||
                modelo.Frecuencia.IdSql <= 0)
            {
                ModelState.AddModelError(
                    "frecuenciaId",
                    "Seleccione una frecuencia.");
            }
        }

        // =====================================================
        // VERIFICAR ID SQL DUPLICADO
        // =====================================================

        private async Task<bool> IdSqlDuplicadoAsync(
            int idSql,
            ObjectId? vueloActual = null)
        {
            var filtro = Builders<Vuelo>.Filter.Eq(
                x => x.IdSql, idSql);

            if (vueloActual.HasValue)
            {
                filtro &= Builders<Vuelo>.Filter.Ne(
                    x => x.Id, vueloActual.Value);
            }

            return await _context.Vuelos
                .Find(filtro)
                .Limit(1)
                .AnyAsync();
        }

        // =====================================================
        // LISTAR Y BUSCAR
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            var datos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .SortByDescending(x => x.FechaOperacion)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(x =>
                    x.Estado.Contains(
                        buscar,
                        StringComparison.OrdinalIgnoreCase)

                    || (x.Ruta?.Origen?.CodigoIATA ?? "")
                        .Contains(buscar, StringComparison.OrdinalIgnoreCase)

                    || (x.Ruta?.Destino?.CodigoIATA ?? "")
                        .Contains(buscar, StringComparison.OrdinalIgnoreCase)

                    || (x.Aeronave?.Matricula ?? "")
                        .Contains(buscar, StringComparison.OrdinalIgnoreCase)

                    || x.IdSql.ToString().Contains(buscar)
                ).ToList();
            }

            ViewBag.Buscar = buscar;

            return View(datos);
        }

        // =====================================================
        // DETALLES
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Vuelos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            return View(dato);
        }

        // =====================================================
        // CREAR - GET
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var modelo = new Vuelo
            {
                FechaOperacion = DateTime.Now,
                Estado = "PROGRAMADO",
                Ruta = new RutaVuelo(),
                Frecuencia = new FrecuenciaVuelo()
            };

            await PrepararListasAsync();

            return View(modelo);
        }

        // =====================================================
        // CREAR - POST
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            Vuelo modelo,
            string? rutaId,
            string? frecuenciaId,
            string? aeronaveId)
        {
            await AsignarDatosAsync(
                modelo,
                rutaId,
                frecuenciaId,
                aeronaveId);

            ValidarVuelo(modelo);

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync(
                    rutaId, aeronaveId, frecuenciaId);

                return View(modelo);
            }

            try
            {
                if (await IdSqlDuplicadoAsync(modelo.IdSql))
                {
                    ModelState.AddModelError(
                        nameof(modelo.IdSql),
                        "Ya existe un vuelo con este código.");

                    await PrepararListasAsync(
                        rutaId, aeronaveId, frecuenciaId);

                    return View(modelo);
                }

                modelo.Id = ObjectId.GenerateNewId();

                await _context.Vuelos.InsertOneAsync(modelo);

                TempData["Mensaje"] =
                    "Vuelo creado correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo guardar el vuelo.");

                await PrepararListasAsync(
                    rutaId, aeronaveId, frecuenciaId);

                return View(modelo);
            }
        }

        // =====================================================
        // EDITAR - GET
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Vuelos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            await PrepararListasAsync(
                dato.Ruta?.RutaId.ToString(),
                dato.Aeronave?.AeronaveId.ToString(),
                dato.Frecuencia?.IdSql.ToString());

            return View(dato);
        }

        // =====================================================
        // EDITAR - POST
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            string id,
            Vuelo modelo,
            string? rutaId,
            string? frecuenciaId,
            string? aeronaveId)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            await AsignarDatosAsync(
                modelo,
                rutaId,
                frecuenciaId,
                aeronaveId);

            ValidarVuelo(modelo);

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync(
                    rutaId, aeronaveId, frecuenciaId);

                return View(modelo);
            }

            try
            {
                if (await IdSqlDuplicadoAsync(
                    modelo.IdSql, objectId))
                {
                    ModelState.AddModelError(
                        nameof(modelo.IdSql),
                        "El código pertenece a otro vuelo.");

                    await PrepararListasAsync(
                        rutaId, aeronaveId, frecuenciaId);

                    return View(modelo);
                }

                modelo.Id = objectId;

                var resultado = await _context.Vuelos
                    .ReplaceOneAsync(
                        x => x.Id == objectId,
                        modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] =
                    "Vuelo actualizado correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo actualizar el vuelo.");

                await PrepararListasAsync(
                    rutaId, aeronaveId, frecuenciaId);

                return View(modelo);
            }
        }

        // =====================================================
        // ELIMINAR - GET
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Vuelos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            return View(dato);
        }

        // =====================================================
        // ELIMINAR - POST
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            try
            {
                // No eliminar vuelos con asignaciones
                var tieneAsignaciones = await _context.Asignaciones
                    .Find(x => x.VueloId == objectId)
                    .Limit(1)
                    .AnyAsync();

                if (tieneAsignaciones)
                {
                    TempData["Mensaje"] =
                        "No se puede eliminar el vuelo porque tiene asignaciones registradas.";

                    return RedirectToAction(nameof(Index));
                }

                var resultado = await _context.Vuelos
                    .DeleteOneAsync(x => x.Id == objectId);

                if (resultado.DeletedCount == 0)
                    return NotFound();

                TempData["Mensaje"] =
                    "Vuelo eliminado correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                TempData["Mensaje"] =
                    "No se pudo eliminar el vuelo.";

                return RedirectToAction(nameof(Index));
            }
        }
    }
}
