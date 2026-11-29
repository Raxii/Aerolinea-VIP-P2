
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize]
    public class RutasController : Controller
    {
        private readonly MongoDbContext _context;

        public RutasController(MongoDbContext context)
        {
            _context = context;
        }

        // =====================================================
        // SERIALIZAR Y LEER FRECUENCIAS
        // =====================================================

        private static string ListaJson<T>(IEnumerable<T> lista)
        {
            var array = new BsonArray();

            foreach (var elemento in lista)
                array.Add(elemento.ToBsonDocument());

            return array.ToJson(
                new MongoDB.Bson.IO.JsonWriterSettings
                {
                    Indent = true
                });
        }

        private static List<T> LeerLista<T>(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new List<T>();

            return BsonSerializer.Deserialize<List<T>>(json);
        }

        private void Preparar(Ruta modelo, string? json = null)
        {
            ViewBag.FrecuenciasJson =
                json ?? ListaJson(modelo.Frecuencias);
        }

        // =====================================================
        // VALIDAR Y ASIGNAR AEROPUERTOS
        // =====================================================

        private async Task<bool> AsignarAeropuertosAsync(
            Ruta modelo,
            string? origenAeropuertoId,
            string? destinoAeropuertoId)
        {
            bool correcto = true;

            modelo.Origen ??= new AeropuertoEmbebido();
            modelo.Destino ??= new AeropuertoEmbebido();

            // ---------------------------------------------
            // AEROPUERTO DE ORIGEN
            // ---------------------------------------------

            if (!ObjectId.TryParse(
                origenAeropuertoId, out var origenId))
            {
                ModelState.AddModelError(
                    "origenAeropuertoId",
                    "Seleccione un aeropuerto de origen.");

                correcto = false;
            }
            else
            {
                var origen = await _context.Aeropuertos
                    .Find(x => x.Id == origenId)
                    .FirstOrDefaultAsync();

                if (origen == null)
                {
                    ModelState.AddModelError(
                        "origenAeropuertoId",
                        "El aeropuerto de origen no existe.");

                    correcto = false;
                }
                else if (!origen.Activo)
                {
                    ModelState.AddModelError(
                        "origenAeropuertoId",
                        "El aeropuerto de origen está inactivo.");

                    correcto = false;
                }
                else
                {
                    modelo.Origen = new AeropuertoEmbebido
                    {
                        AeropuertoId = origen.Id,
                        CodigoIATA = origen.CodigoIATA,
                        Nombre = origen.Nombre,
                        Localidad = origen.Localidad
                    };
                }
            }

            // ---------------------------------------------
            // AEROPUERTO DE DESTINO
            // ---------------------------------------------

            if (!ObjectId.TryParse(
                destinoAeropuertoId, out var destinoId))
            {
                ModelState.AddModelError(
                    "destinoAeropuertoId",
                    "Seleccione un aeropuerto de destino.");

                correcto = false;
            }
            else
            {
                var destino = await _context.Aeropuertos
                    .Find(x => x.Id == destinoId)
                    .FirstOrDefaultAsync();

                if (destino == null)
                {
                    ModelState.AddModelError(
                        "destinoAeropuertoId",
                        "El aeropuerto de destino no existe.");

                    correcto = false;
                }
                else if (!destino.Activo)
                {
                    ModelState.AddModelError(
                        "destinoAeropuertoId",
                        "El aeropuerto de destino está inactivo.");

                    correcto = false;
                }
                else
                {
                    modelo.Destino = new AeropuertoEmbebido
                    {
                        AeropuertoId = destino.Id,
                        CodigoIATA = destino.CodigoIATA,
                        Nombre = destino.Nombre,
                        Localidad = destino.Localidad
                    };
                }
            }

            // ---------------------------------------------
            // EVITAR MISMO ORIGEN Y DESTINO
            // ---------------------------------------------

            if (ObjectId.TryParse(origenAeropuertoId, out origenId)
                && ObjectId.TryParse(destinoAeropuertoId, out destinoId)
                && origenId == destinoId)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "El aeropuerto de origen y destino deben ser diferentes.");

                correcto = false;
            }

            return correcto;
        }

        // =====================================================
        // VALIDAR FRECUENCIAS Y DATOS DE LA RUTA
        // =====================================================

        private void ValidarRuta(Ruta modelo)
        {
            if (modelo.IdSql <= 0)
            {
                ModelState.AddModelError(
                    nameof(modelo.IdSql),
                    "El código SQL debe ser mayor que cero.");
            }

            if (modelo.TarifaReferencial <= 0 ||
                double.IsNaN(modelo.TarifaReferencial) ||
                double.IsInfinity(modelo.TarifaReferencial))
            {
                ModelState.AddModelError(
                    nameof(modelo.TarifaReferencial),
                    "La tarifa referencial debe ser mayor que cero.");
            }

            if (modelo.Frecuencias == null)
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "La lista de frecuencias no puede ser nula.");

                return;
            }

            // ---------------------------------------------
            // VALIDAR CADA FRECUENCIA
            // ---------------------------------------------

            foreach (var frecuencia in modelo.Frecuencias)
            {
                if (frecuencia == null)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "Existe una frecuencia vacía.");

                    continue;
                }

                if (frecuencia.IdSql <= 0)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "El código de cada frecuencia debe ser mayor que cero.");
                }

                if (frecuencia.DiaSemana < 1 ||
                    frecuencia.DiaSemana > 7)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "El día de la semana debe estar entre 1 y 7.");
                }

                if (!TimeOnly.TryParse(
                    frecuencia.HoraSalida, out _))
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "Ingrese una hora de salida válida.");
                }

                if (!TimeOnly.TryParse(
                    frecuencia.HoraLlegada, out _))
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "Ingrese una hora de llegada válida.");
                }
            }

            // ---------------------------------------------
            // EVITAR CÓDIGOS REPETIDOS EN FRECUENCIAS
            // ---------------------------------------------

            if (modelo.Frecuencias
                .Where(x => x != null)
                .GroupBy(x => x.IdSql)
                .Any(g => g.Count() > 1))
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "No pueden existir códigos de frecuencia duplicados.");
            }
        }

        // =====================================================
        // VERIFICAR ID SQL DUPLICADO
        // =====================================================

        private async Task<bool> IdSqlDuplicadoAsync(
            int idSql,
            ObjectId? rutaActual = null)
        {
            var filtro = Builders<Ruta>.Filter.Eq(
                x => x.IdSql, idSql);

            if (rutaActual.HasValue)
            {
                filtro &= Builders<Ruta>.Filter.Ne(
                    x => x.Id, rutaActual.Value);
            }

            return await _context.Rutas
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
            var datos = await _context.Rutas
                .Find(Builders<Ruta>.Filter.Empty)
                .SortBy(x => x.IdSql)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(x =>
                    (x.Origen?.CodigoIATA ?? "")
                        .Contains(buscar,
                            StringComparison.OrdinalIgnoreCase)

                    || (x.Destino?.CodigoIATA ?? "")
                        .Contains(buscar,
                            StringComparison.OrdinalIgnoreCase)

                    || (x.Origen?.Localidad ?? "")
                        .Contains(buscar,
                            StringComparison.OrdinalIgnoreCase)

                    || (x.Destino?.Localidad ?? "")
                        .Contains(buscar,
                            StringComparison.OrdinalIgnoreCase)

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

            var dato = await _context.Rutas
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
        public IActionResult Create()
        {
            var modelo = new Ruta
            {
                Activa = true,
                Frecuencias = new List<FrecuenciaRuta>()
            };

            Preparar(modelo, "[]");

            return View(modelo);
        }

        // =====================================================
        // CREAR - POST
        // =====================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            Ruta modelo,
            string? origenAeropuertoId,
            string? destinoAeropuertoId,
            string? frecuenciasJson)
        {
            // Inicializar colecciones
            modelo.Frecuencias = new List<FrecuenciaRuta>();

            // Leer frecuencias
            try
            {
                modelo.Frecuencias =
                    LeerLista<FrecuenciaRuta>(frecuenciasJson);
            }
            catch (Exception)
            {
                ModelState.AddModelError(
                    "frecuenciasJson",
                    "La estructura JSON de frecuencias no es válida.");
            }

            // Validar aeropuertos
            await AsignarAeropuertosAsync(
                modelo,
                origenAeropuertoId,
                destinoAeropuertoId);

            // Validar reglas de negocio
            ValidarRuta(modelo);

            if (!ModelState.IsValid)
            {
                Preparar(modelo, frecuenciasJson);
                return View(modelo);
            }

            try
            {
                if (await IdSqlDuplicadoAsync(modelo.IdSql))
                {
                    ModelState.AddModelError(
                        nameof(modelo.IdSql),
                        "Ya existe una ruta con este código SQL.");

                    Preparar(modelo, frecuenciasJson);

                    return View(modelo);
                }

                modelo.Id = ObjectId.GenerateNewId();

                await _context.Rutas.InsertOneAsync(modelo);

                TempData["Mensaje"] =
                    "Ruta creada correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo guardar la ruta en MongoDB.");

                Preparar(modelo, frecuenciasJson);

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

            var dato = await _context.Rutas
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            Preparar(dato);

            ViewBag.OrigenId =
                dato.Origen.AeropuertoId.ToString();

            ViewBag.DestinoId =
                dato.Destino.AeropuertoId.ToString();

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
            Ruta modelo,
            string? origenAeropuertoId,
            string? destinoAeropuertoId,
            string? frecuenciasJson)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            modelo.Frecuencias = new List<FrecuenciaRuta>();

            try
            {
                modelo.Frecuencias =
                    LeerLista<FrecuenciaRuta>(frecuenciasJson);
            }
            catch (Exception)
            {
                ModelState.AddModelError(
                    "frecuenciasJson",
                    "La estructura JSON de frecuencias no es válida.");
            }

            await AsignarAeropuertosAsync(
                modelo,
                origenAeropuertoId,
                destinoAeropuertoId);

            ValidarRuta(modelo);

            if (!ModelState.IsValid)
            {
                PrepararEdicion(
                    modelo,
                    frecuenciasJson,
                    origenAeropuertoId,
                    destinoAeropuertoId);

                return View(modelo);
            }

            try
            {
                if (await IdSqlDuplicadoAsync(
                    modelo.IdSql, objectId))
                {
                    ModelState.AddModelError(
                        nameof(modelo.IdSql),
                        "El código SQL pertenece a otra ruta.");

                    PrepararEdicion(
                        modelo,
                        frecuenciasJson,
                        origenAeropuertoId,
                        destinoAeropuertoId);

                    return View(modelo);
                }

                modelo.Id = objectId;

                var resultado = await _context.Rutas
                    .ReplaceOneAsync(
                        x => x.Id == objectId,
                        modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] =
                    "Ruta actualizada correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo actualizar la ruta.");

                PrepararEdicion(
                    modelo,
                    frecuenciasJson,
                    origenAeropuertoId,
                    destinoAeropuertoId);

                return View(modelo);
            }
        }

        // =====================================================
        // PREPARAR DATOS DE EDICIÓN
        // =====================================================

        private void PrepararEdicion(
            Ruta modelo,
            string? json,
            string? origenId,
            string? destinoId)
        {
            Preparar(modelo, json);

            ViewBag.OrigenId = origenId;
            ViewBag.DestinoId = destinoId;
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

            var dato = await _context.Rutas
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
                // No eliminar rutas utilizadas por vuelos
                var tieneVuelos = await _context.Vuelos
                    .Find(x => x.Ruta.RutaId == objectId)
                    .Limit(1)
                    .AnyAsync();

                if (tieneVuelos)
                {
                    TempData["Mensaje"] =
                        "No se puede eliminar la ruta porque tiene vuelos registrados.";

                    return RedirectToAction(nameof(Index));
                }

                var resultado = await _context.Rutas
                    .DeleteOneAsync(x => x.Id == objectId);

                if (resultado.DeletedCount == 0)
                    return NotFound();

                TempData["Mensaje"] =
                    "Ruta eliminada correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                TempData["Mensaje"] =
                    "No se pudo eliminar la ruta.";

                return RedirectToAction(nameof(Index));
            }
        }
    }
}
