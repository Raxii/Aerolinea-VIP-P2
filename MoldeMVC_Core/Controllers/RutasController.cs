using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize]
    public class RutasController : Controller
    {
        private readonly MongoDbContext _context;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public RutasController(MongoDbContext context)
        {
            _context = context;
        }

        // =========================================================
        // PREPARAR DATOS PARA CREATE Y EDIT
        // =========================================================

        private async Task PrepararFormularioAsync(
            Ruta modelo,
            string? frecuenciasJson = null,
            string? origenId = null,
            string? destinoId = null,
            IEnumerable<int>? frecuenciasProtegidas = null)
        {
            ViewBag.Aeropuertos = await _context.Aeropuertos
                .Find(_ => true)
                .SortBy(x => x.CodigoIATA)
                .ToListAsync();

            ViewBag.OrigenSeleccionado = origenId
                ?? (modelo.Origen.AeropuertoId == ObjectId.Empty
                    ? ""
                    : modelo.Origen.AeropuertoId.ToString());

            ViewBag.DestinoSeleccionado = destinoId
                ?? (modelo.Destino.AeropuertoId == ObjectId.Empty
                    ? ""
                    : modelo.Destino.AeropuertoId.ToString());

            ViewBag.FrecuenciasJson = frecuenciasJson
                ?? JsonSerializer.Serialize(modelo.Frecuencias ?? new List<FrecuenciaRuta>());

            ViewBag.FrecuenciasProtegidasJson =
                JsonSerializer.Serialize(frecuenciasProtegidas ?? Enumerable.Empty<int>());
        }

        // =========================================================
        // LEER Y VALIDAR JSON DE FRECUENCIAS
        // FrecuenciaRuta se reutiliza desde Models/Subdocumentos.cs.
        // No se crea otra clase ni otra colección.
        // =========================================================

        private List<FrecuenciaRuta> LeerFrecuencias(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "Agregue al menos un horario de operación.");

                return new List<FrecuenciaRuta>();
            }

            try
            {
                return JsonSerializer.Deserialize<List<FrecuenciaRuta>>(
                    json,
                    JsonOptions) ?? new List<FrecuenciaRuta>();
            }
            catch (JsonException)
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "No se pudieron interpretar los horarios. Vuelva a agregarlos.");

                return new List<FrecuenciaRuta>();
            }
        }

        private void ValidarFrecuencias(
            List<FrecuenciaRuta> frecuencias,
            bool rutaActiva)
        {
            if (frecuencias == null || frecuencias.Count == 0)
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "Agregue al menos un horario de operación.");

                return;
            }

            for (int i = 0; i < frecuencias.Count; i++)
            {
                var frecuencia = frecuencias[i];

                if (frecuencia.DiaSemana < 1 || frecuencia.DiaSemana > 7)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        $"El horario {i + 1} tiene un día de operación inválido.");
                }

                bool salidaValida = TimeOnly.TryParseExact(
                    frecuencia.HoraSalida,
                    "HH:mm",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out _);

                bool llegadaValida = TimeOnly.TryParseExact(
                    frecuencia.HoraLlegada,
                    "HH:mm",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out _);

                if (!salidaValida || !llegadaValida)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        $"Complete correctamente las horas del horario {i + 1}.");
                }
                else if (frecuencia.HoraSalida == frecuencia.HoraLlegada)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        $"La salida y llegada del horario {i + 1} no pueden ser iguales.");
                }
            }

            var duplicadas = frecuencias
                .GroupBy(x => new
                {
                    x.DiaSemana,
                    Hora = (x.HoraSalida ?? "").Trim()
                })
                .Any(g => g.Count() > 1);

            if (duplicadas)
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "No puede registrar dos horarios con el mismo día y hora de salida.");
            }

            if (rutaActiva && !frecuencias.Any(x => x.Activa))
            {
                ModelState.AddModelError(
                    "Frecuencias",
                    "Una ruta activa debe tener al menos un horario activo.");
            }
        }

        // =========================================================
        // ASIGNAR AEROPUERTOS REALES A LA RUTA
        // Los datos embebidos se copian desde la colección aeropuertos.
        // No se confía en nombres o códigos enviados desde el navegador.
        // =========================================================

        private async Task<bool> AsignarAeropuertosAsync(
            Ruta modelo,
            string? origenAeropuertoId,
            string? destinoAeropuertoId,
            ObjectId? origenActual = null,
            ObjectId? destinoActual = null)
        {
            bool correcto = true;

            if (!ObjectId.TryParse(origenAeropuertoId, out var origenId))
            {
                ModelState.AddModelError(
                    "origenAeropuertoId",
                    "Seleccione un aeropuerto de origen válido.");

                correcto = false;
            }

            if (!ObjectId.TryParse(destinoAeropuertoId, out var destinoId))
            {
                ModelState.AddModelError(
                    "destinoAeropuertoId",
                    "Seleccione un aeropuerto de destino válido.");

                correcto = false;
            }

            if (!correcto)
                return false;

            if (origenId == destinoId)
            {
                ModelState.AddModelError(
                    "destinoAeropuertoId",
                    "El aeropuerto de origen y destino deben ser diferentes.");

                return false;
            }

            var origen = await _context.Aeropuertos
                .Find(x => x.Id == origenId)
                .FirstOrDefaultAsync();

            var destino = await _context.Aeropuertos
                .Find(x => x.Id == destinoId)
                .FirstOrDefaultAsync();

            if (origen == null)
            {
                ModelState.AddModelError(
                    "origenAeropuertoId",
                    "El aeropuerto de origen ya no existe.");

                correcto = false;
            }

            if (destino == null)
            {
                ModelState.AddModelError(
                    "destinoAeropuertoId",
                    "El aeropuerto de destino ya no existe.");

                correcto = false;
            }

            if (!correcto)
                return false;

            // En edición se permite conservar un aeropuerto que fue
            // desactivado después de haber sido asignado a esta ruta.
            bool origenEraActual = origenActual.HasValue &&
                                   origenId == origenActual.Value;

            bool destinoEraActual = destinoActual.HasValue &&
                                    destinoId == destinoActual.Value;

            if (!origen!.Activo && !origenEraActual)
            {
                ModelState.AddModelError(
                    "origenAeropuertoId",
                    "No puede seleccionar un aeropuerto de origen inactivo.");
                correcto = false;
            }

            if (!destino!.Activo && !destinoEraActual)
            {
                ModelState.AddModelError(
                    "destinoAeropuertoId",
                    "No puede seleccionar un aeropuerto de destino inactivo.");
                correcto = false;
            }

            if (!correcto)
                return false;

            modelo.Origen = new AeropuertoEmbebido
            {
                AeropuertoId = origen.Id,
                CodigoIATA = origen.CodigoIATA,
                Nombre = origen.Nombre,
                Localidad = origen.Localidad
            };

            modelo.Destino = new AeropuertoEmbebido
            {
                AeropuertoId = destino.Id,
                CodigoIATA = destino.CodigoIATA,
                Nombre = destino.Nombre,
                Localidad = destino.Localidad
            };

            return true;
        }

        // =========================================================
        // VUELOS QUE UTILIZAN UNA RUTA Y SUS FRECUENCIAS
        // =========================================================

        private async Task<List<Vuelo>> ObtenerVuelosDeRutaAsync(ObjectId rutaId)
        {
            return await _context.Vuelos
                .Find(x => x.Ruta.RutaId == rutaId)
                .ToListAsync();
        }

        private static List<int> ObtenerFrecuenciasProtegidas(
            IEnumerable<Vuelo> vuelos)
        {
            return vuelos
                .Where(x => x.Frecuencia != null && x.Frecuencia.IdSql > 0)
                .Select(x => x.Frecuencia.IdSql)
                .Distinct()
                .ToList();
        }

        private void ValidarFrecuenciasProtegidas(
            List<FrecuenciaRuta> originales,
            List<FrecuenciaRuta> enviadas,
            List<int> idsProtegidos)
        {
            foreach (int idProtegido in idsProtegidos)
            {
                var original = originales.FirstOrDefault(
                    x => x.IdSql == idProtegido);

                var enviada = enviadas.FirstOrDefault(
                    x => x.IdSql == idProtegido);

                if (original == null || enviada == null)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        $"El horario {idProtegido} está asociado a un vuelo y no puede eliminarse.");

                    continue;
                }

                bool cambio =
                    original.DiaSemana != enviada.DiaSemana ||
                    original.HoraSalida != enviada.HoraSalida ||
                    original.HoraLlegada != enviada.HoraLlegada ||
                    original.Activa != enviada.Activa;

                if (cambio)
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        $"El horario {idProtegido} está asociado a un vuelo y no puede modificarse ni desactivarse.");
                }
            }
        }

        // =========================================================
        // ASIGNAR IDENTIFICADORES INTERNOS A LAS FRECUENCIAS
        // IdSql es un campo que ya existe en Subdocumentos.cs.
        // No requiere índice, colección ni cambio de esquema.
        // =========================================================

        private void AsignarIdsFrecuenciasNuevas(
            List<FrecuenciaRuta> frecuencias)
        {
            for (int i = 0; i < frecuencias.Count; i++)
                frecuencias[i].IdSql = i + 1;
        }

        private bool AsignarIdsFrecuenciasEditadas(
            List<FrecuenciaRuta> enviadas,
            List<FrecuenciaRuta> originales)
        {
            var idsOriginales = originales
                .Select(x => x.IdSql)
                .Where(x => x > 0)
                .ToHashSet();

            var idsRecibidos = new HashSet<int>();

            int siguienteId = originales
                .Select(x => x.IdSql)
                .DefaultIfEmpty(0)
                .Max() + 1;

            foreach (var frecuencia in enviadas)
            {
                if (frecuencia.IdSql <= 0)
                {
                    frecuencia.IdSql = siguienteId++;
                    continue;
                }

                if (!idsOriginales.Contains(frecuencia.IdSql))
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "Se recibió un identificador de horario que no pertenece a esta ruta.");

                    return false;
                }

                if (!idsRecibidos.Add(frecuencia.IdSql))
                {
                    ModelState.AddModelError(
                        "Frecuencias",
                        "Se encontró un identificador de horario duplicado.");

                    return false;
                }
            }

            return true;
        }

        // =========================================================
        // LISTAR RUTAS
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            var datos = await _context.Rutas
                .Find(_ => true)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(x =>
                    (x.Origen.CodigoIATA ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Origen.Nombre ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Origen.Localidad ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Destino.CodigoIATA ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Destino.Nombre ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Destino.Localidad ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                ).ToList();
            }

            ViewBag.Buscar = buscar;
            return View(datos.OrderBy(x => x.Origen.CodigoIATA).ToList());
        }

        // =========================================================
        // DETALLES
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var ruta = await _context.Rutas
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (ruta == null)
                return NotFound();

            return View(ruta);
        }

        // =========================================================
        // CREAR RUTA
        // =========================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var modelo = new Ruta
            {
                Activa = true,
                Frecuencias = new List<FrecuenciaRuta>()
            };

            await PrepararFormularioAsync(modelo, "[]");
            return View(modelo);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            Ruta modelo,
            string? origenAeropuertoId,
            string? destinoAeropuertoId,
            string? frecuenciasJson)
        {
            await AsignarAeropuertosAsync(
                modelo,
                origenAeropuertoId,
                destinoAeropuertoId);

            modelo.Frecuencias = LeerFrecuencias(frecuenciasJson);

            ValidarFrecuencias(modelo.Frecuencias, modelo.Activa);

            if (modelo.TarifaReferencial <= 0 ||
                double.IsNaN(modelo.TarifaReferencial) ||
                double.IsInfinity(modelo.TarifaReferencial))
            {
                ModelState.AddModelError(
                    nameof(modelo.TarifaReferencial),
                    "Ingrese una tarifa mayor que cero.");
            }

            if (!ModelState.IsValid)
            {
                await PrepararFormularioAsync(
                    modelo,
                    frecuenciasJson,
                    origenAeropuertoId,
                    destinoAeropuertoId);

                return View(modelo);
            }

            try
            {
                var ultimaRuta = await _context.Rutas
                    .Find(_ => true)
                    .SortByDescending(x => x.IdSql)
                    .FirstOrDefaultAsync();

                modelo.Id = ObjectId.GenerateNewId();
                modelo.IdSql = (ultimaRuta?.IdSql ?? 0) + 1;

                AsignarIdsFrecuenciasNuevas(modelo.Frecuencias);

                await _context.Rutas.InsertOneAsync(modelo);

                TempData["Mensaje"] = "La ruta se registró correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo guardar la ruta. Revise los datos e intente nuevamente.");

                await PrepararFormularioAsync(
                    modelo,
                    frecuenciasJson,
                    origenAeropuertoId,
                    destinoAeropuertoId);

                return View(modelo);
            }
        }

        // =========================================================
        // EDITAR RUTA
        // =========================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var ruta = await _context.Rutas
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (ruta == null)
                return NotFound();

            var vuelos = await ObtenerVuelosDeRutaAsync(objectId);
            var protegidas = ObtenerFrecuenciasProtegidas(vuelos);

            await PrepararFormularioAsync(
                ruta,
                frecuenciasProtegidas: protegidas);

            return View(ruta);
        }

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

            var original = await _context.Rutas
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (original == null)
                return NotFound();

            var vuelos = await ObtenerVuelosDeRutaAsync(objectId);
            var protegidas = ObtenerFrecuenciasProtegidas(vuelos);

            await AsignarAeropuertosAsync(
                modelo,
                origenAeropuertoId,
                destinoAeropuertoId,
                original.Origen.AeropuertoId,
                original.Destino.AeropuertoId);

            modelo.Frecuencias = LeerFrecuencias(frecuenciasJson);

            ValidarFrecuenciasProtegidas(
                original.Frecuencias ?? new List<FrecuenciaRuta>(),
                modelo.Frecuencias,
                protegidas);

            AsignarIdsFrecuenciasEditadas(
                modelo.Frecuencias,
                original.Frecuencias ?? new List<FrecuenciaRuta>());

            ValidarFrecuencias(modelo.Frecuencias, modelo.Activa);

            if (modelo.TarifaReferencial <= 0 ||
                double.IsNaN(modelo.TarifaReferencial) ||
                double.IsInfinity(modelo.TarifaReferencial))
            {
                ModelState.AddModelError(
                    nameof(modelo.TarifaReferencial),
                    "Ingrese una tarifa mayor que cero.");
            }

            if (!ModelState.IsValid)
            {
                await PrepararFormularioAsync(
                    modelo,
                    frecuenciasJson,
                    origenAeropuertoId,
                    destinoAeropuertoId,
                    protegidas);

                return View(modelo);
            }

            try
            {
                modelo.Id = original.Id;
                modelo.IdSql = original.IdSql;

                var resultado = await _context.Rutas.ReplaceOneAsync(
                    x => x.Id == objectId,
                    modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "La ruta se actualizó correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo actualizar la ruta. Intente nuevamente.");

                await PrepararFormularioAsync(
                    modelo,
                    frecuenciasJson,
                    origenAeropuertoId,
                    destinoAeropuertoId,
                    protegidas);

                return View(modelo);
            }
        }

        // =========================================================
        // ELIMINAR RUTA
        // No se permite eliminar una ruta utilizada por vuelos.
        // =========================================================

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var ruta = await _context.Rutas
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (ruta == null)
                return NotFound();

            return View(ruta);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var ruta = await _context.Rutas
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (ruta == null)
                return NotFound();

            var vueloRelacionado = await _context.Vuelos
                .Find(x => x.Ruta.RutaId == objectId)
                .FirstOrDefaultAsync();

            if (vueloRelacionado != null)
            {
                TempData["Error"] =
                    "No se puede eliminar esta ruta porque está asociada a uno o más vuelos.";

                return RedirectToAction(nameof(Index));
            }

            await _context.Rutas.DeleteOneAsync(x => x.Id == objectId);

            TempData["Mensaje"] = "La ruta se eliminó correctamente.";
            return RedirectToAction(nameof(Index));
        }
    }
}
