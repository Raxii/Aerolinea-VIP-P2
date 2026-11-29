using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;
using System.Globalization;

namespace MoldeMVC_Core.Controllers
{
    [Authorize]
    public class VuelosController : Controller
    {
        private const string EstadoProgramado = "PROGRAMADO";
        private readonly MongoDbContext _context;

        public VuelosController(MongoDbContext context)
        {
            _context = context;
        }

        // Carga las rutas, aeronaves y estados que ya existen.
        // No crea ni modifica colecciones ni documentos.
        private async Task PrepararListasAsync(
            string? rutaFrecuencia = null,
            string? aeronaveId = null,
            string? estadoActual = null)
        {
            ViewBag.Rutas = await _context.Rutas
                .Find(Builders<Ruta>.Filter.Empty)
                .SortBy(x => x.IdSql)
                .ToListAsync();

            ViewBag.Aeronaves = await _context.Aeronaves
                .Find(Builders<Aeronave>.Filter.Empty)
                .SortBy(x => x.Matricula)
                .ToListAsync();

            var estadosExistentes = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .Project(x => x.Estado)
                .ToListAsync();

            ViewBag.Estados = estadosExistentes
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Append(EstadoProgramado)
                .Append(estadoActual ?? string.Empty)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x)
                .ToList();

            ViewBag.RutaFrecuenciaSeleccionada = rutaFrecuencia ?? string.Empty;
            ViewBag.AeronaveSeleccionada = aeronaveId ?? string.Empty;
        }

        private static bool IntentarSepararRutaFrecuencia(
            string? valor,
            out ObjectId rutaId,
            out int frecuenciaId)
        {
            rutaId = ObjectId.Empty;
            frecuenciaId = 0;

            if (string.IsNullOrWhiteSpace(valor))
                return false;

            var partes = valor.Split('|');

            return partes.Length == 2
                && ObjectId.TryParse(partes[0], out rutaId)
                && int.TryParse(partes[1], out frecuenciaId)
                && frecuenciaId > 0;
        }

        // Copia los datos vigentes de Ruta y Frecuencia a los subdocumentos
        // que ya forman parte del modelo Vuelo.
        private async Task AsignarDatosAsync(
            Vuelo modelo,
            string? rutaFrecuencia,
            string? aeronaveId,
            Vuelo? vueloActual = null)
        {
            modelo.Ruta = new RutaVuelo();
            modelo.Frecuencia = new FrecuenciaVuelo();
            modelo.Aeronave = null;

            if (!IntentarSepararRutaFrecuencia(
                rutaFrecuencia, out var idRuta, out var idFrecuencia))
            {
                ModelState.AddModelError(
                    "rutaFrecuencia",
                    "Seleccione una ruta y una frecuencia de operación.");
            }
            else
            {
                var ruta = await _context.Rutas
                    .Find(x => x.Id == idRuta)
                    .FirstOrDefaultAsync();

                bool esRutaActual = vueloActual != null
                    && vueloActual.Ruta != null
                    && vueloActual.Ruta.RutaId == idRuta;

                if (ruta == null || (!ruta.Activa && !esRutaActual))
                {
                    ModelState.AddModelError(
                        "rutaFrecuencia",
                        "La ruta seleccionada no existe o está inactiva.");
                }
                else
                {
                    var frecuencia = ruta.Frecuencias?
                        .FirstOrDefault(x => x.IdSql == idFrecuencia);

                    bool esFrecuenciaActual = esRutaActual
                        && vueloActual!.Frecuencia != null
                        && vueloActual.Frecuencia.IdSql == idFrecuencia;

                    if (frecuencia == null || (!frecuencia.Activa && !esFrecuenciaActual))
                    {
                        ModelState.AddModelError(
                            "rutaFrecuencia",
                            "La frecuencia seleccionada no pertenece a la ruta o está inactiva.");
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

                        modelo.Frecuencia = new FrecuenciaVuelo
                        {
                            IdSql = frecuencia.IdSql,
                            DiaSemana = frecuencia.DiaSemana,
                            HoraSalida = frecuencia.HoraSalida,
                            HoraLlegada = frecuencia.HoraLlegada
                        };

                        if (modelo.FechaOperacion == DateTime.MinValue)
                        {
                            ModelState.AddModelError(
                                nameof(modelo.FechaOperacion),
                                "Ingrese una fecha de operación válida.");
                        }
                        else
                        {
                            int diaOperacion =
                                ((int)modelo.FechaOperacion.DayOfWeek + 6) % 7 + 1;

                            if (diaOperacion != frecuencia.DiaSemana)
                            {
                                ModelState.AddModelError(
                                    nameof(modelo.FechaOperacion),
                                    "La fecha seleccionada no corresponde al día de operación de la frecuencia.");
                            }
                        }
                    }
                }
            }

            // La aeronave es opcional: puede asignarse posteriormente.
            if (string.IsNullOrWhiteSpace(aeronaveId))
                return;

            if (!ObjectId.TryParse(aeronaveId, out var idAeronave))
            {
                ModelState.AddModelError(
                    "aeronaveId",
                    "Seleccione una aeronave válida.");
                return;
            }

            var aeronave = await _context.Aeronaves
                .Find(x => x.Id == idAeronave)
                .FirstOrDefaultAsync();

            if (aeronave == null)
            {
                ModelState.AddModelError(
                    "aeronaveId",
                    "La aeronave seleccionada no existe.");
                return;
            }

            // Se conserva la regla de capacidad máxima que ya tenía el proyecto.
            if (aeronave.Modelo == null
                || aeronave.Modelo.CapacidadAsientos < 1
                || aeronave.Modelo.CapacidadAsientos > 7
                || aeronave.Asientos == null
                || aeronave.Asientos.Count > 7
                || aeronave.Asientos.Count > aeronave.Modelo.CapacidadAsientos)
            {
                ModelState.AddModelError(
                    "aeronaveId",
                    "La configuración de asientos de la aeronave no es válida.");
                return;
            }

            modelo.Aeronave = new AeronaveVuelo
            {
                AeronaveId = aeronave.Id,
                Matricula = aeronave.Matricula,
                Modelo = aeronave.Modelo.Nombre,
                Fabricante = aeronave.Modelo.Fabricante,
                CapacidadAsientos = aeronave.Modelo.CapacidadAsientos
            };
        }

        private void ValidarVuelo(Vuelo modelo)
        {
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
                    "Seleccione un estado para el vuelo.");
            }

            var estadosPermitidos = ViewBag.Estados as IEnumerable<string>
                ?? new[] { EstadoProgramado };

            if (!estadosPermitidos.Contains(
                modelo.Estado ?? string.Empty,
                StringComparer.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(
                    nameof(modelo.Estado),
                    "El estado seleccionado no es válido.");
            }

            if (modelo.Ruta == null || modelo.Ruta.RutaId == ObjectId.Empty)
            {
                ModelState.AddModelError(
                    "rutaFrecuencia",
                    "Seleccione una ruta.");
            }

            if (modelo.Frecuencia == null || modelo.Frecuencia.IdSql <= 0)
            {
                ModelState.AddModelError(
                    "rutaFrecuencia",
                    "Seleccione una frecuencia.");
            }
        }

        // IdSql se conserva porque pertenece al esquema actual del documento,
        // pero se genera internamente y nunca se solicita al usuario.
        private async Task<int> ObtenerSiguienteIdSqlAsync()
        {
            var ultimo = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .SortByDescending(x => x.IdSql)
                .Limit(1)
                .FirstOrDefaultAsync();

            int siguiente = (ultimo?.IdSql ?? 0) + 1;

            while (await _context.Vuelos
                .Find(x => x.IdSql == siguiente)
                .Limit(1)
                .AnyAsync())
            {
                siguiente++;
            }

            return siguiente;
        }

        private async Task<bool> ExisteVueloDuplicadoAsync(
            Vuelo modelo,
            ObjectId? vueloActualId = null)
        {
            var inicioDia = modelo.FechaOperacion.Date;
            var filtro = Builders<Vuelo>.Filter.And(
                Builders<Vuelo>.Filter.Eq(
                    x => x.Ruta.RutaId, modelo.Ruta.RutaId),
                Builders<Vuelo>.Filter.Eq(
                    x => x.Frecuencia.IdSql, modelo.Frecuencia.IdSql),
                Builders<Vuelo>.Filter.Gte(
                    x => x.FechaOperacion, inicioDia),
                Builders<Vuelo>.Filter.Lt(
                    x => x.FechaOperacion, inicioDia.AddDays(1)));

            if (vueloActualId.HasValue)
            {
                filtro &= Builders<Vuelo>.Filter.Ne(
                    x => x.Id, vueloActualId.Value);
            }

            return await _context.Vuelos
                .Find(filtro)
                .Limit(1)
                .AnyAsync();
        }

        private static bool ObtenerIntervalo(
            DateTime fecha,
            string? horaSalida,
            string? horaLlegada,
            out DateTime inicio,
            out DateTime fin)
        {
            inicio = DateTime.MinValue;
            fin = DateTime.MinValue;

            if (!TimeSpan.TryParse(
                    horaSalida, CultureInfo.InvariantCulture, out var salida)
                || !TimeSpan.TryParse(
                    horaLlegada, CultureInfo.InvariantCulture, out var llegada))
            {
                return false;
            }

            inicio = fecha.Date.Add(salida);
            fin = fecha.Date.Add(llegada);

            // Permite horarios cuya llegada ocurre después de medianoche.
            if (fin <= inicio)
                fin = fin.AddDays(1);

            return true;
        }

        private async Task<bool> AeronaveTieneCruceHorarioAsync(
            Vuelo modelo,
            ObjectId? vueloActualId = null)
        {
            if (modelo.Aeronave == null)
                return false;

            if (!ObtenerIntervalo(
                modelo.FechaOperacion,
                modelo.Frecuencia.HoraSalida,
                modelo.Frecuencia.HoraLlegada,
                out var inicioNuevo,
                out var finNuevo))
            {
                ModelState.AddModelError(
                    "rutaFrecuencia",
                    "La frecuencia tiene un formato de hora no válido.");
                return true;
            }

            var vuelosConAeronave = await _context.Vuelos
                .Find(x => x.Aeronave != null
                    && x.Aeronave.AeronaveId == modelo.Aeronave.AeronaveId)
                .ToListAsync();

            foreach (var existente in vuelosConAeronave)
            {
                if (vueloActualId.HasValue && existente.Id == vueloActualId.Value)
                    continue;

                if (existente.Frecuencia == null)
                    continue;

                if (!ObtenerIntervalo(
                    existente.FechaOperacion,
                    existente.Frecuencia.HoraSalida,
                    existente.Frecuencia.HoraLlegada,
                    out var inicioExistente,
                    out var finExistente))
                {
                    continue;
                }

                if (inicioNuevo < finExistente && inicioExistente < finNuevo)
                    return true;
            }

            return false;
        }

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
                    (x.Estado ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || (x.Ruta?.Origen?.CodigoIATA ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || (x.Ruta?.Destino?.CodigoIATA ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || (x.Aeronave?.Matricula ?? "").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || x.FechaOperacion.ToString("dd/MM/yyyy").Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
                    || NombreDia(x.Frecuencia?.DiaSemana ?? 0).Contains(
                        buscar, StringComparison.OrdinalIgnoreCase)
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

            var dato = await _context.Vuelos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var modelo = new Vuelo
            {
                FechaOperacion = DateTime.Today,
                Estado = EstadoProgramado,
                Ruta = new RutaVuelo(),
                Frecuencia = new FrecuenciaVuelo()
            };

            await PrepararListasAsync();
            return View(modelo);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            Vuelo modelo,
            string? rutaFrecuencia,
            string? aeronaveId)
        {
            modelo.Estado = EstadoProgramado;

            await AsignarDatosAsync(modelo, rutaFrecuencia, aeronaveId);

            modelo.IdSql = await ObtenerSiguienteIdSqlAsync();
            ValidarVuelo(modelo);

            if (ModelState.IsValid
                && await ExisteVueloDuplicadoAsync(modelo))
            {
                ModelState.AddModelError(
                    "rutaFrecuencia",
                    "Ya existe un vuelo programado con esa ruta, frecuencia y fecha.");
            }

            if (ModelState.IsValid
                && await AeronaveTieneCruceHorarioAsync(modelo))
            {
                ModelState.AddModelError(
                    "aeronaveId",
                    "La aeronave ya tiene otro vuelo en un horario que se cruza con el seleccionado.");
            }

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync(rutaFrecuencia, aeronaveId);
                return View(modelo);
            }

            try
            {
                modelo.Id = ObjectId.GenerateNewId();

                await _context.Vuelos.InsertOneAsync(modelo);

                TempData["Mensaje"] = "Vuelo programado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo guardar el vuelo. Verifique la conexión con MongoDB.");

                await PrepararListasAsync(rutaFrecuencia, aeronaveId);
                return View(modelo);
            }
        }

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

            string seleccion = $"{dato.Ruta?.RutaId}|{dato.Frecuencia?.IdSql}";

            await PrepararListasAsync(
                seleccion,
                dato.Aeronave?.AeronaveId.ToString(),
                dato.Estado);

            return View(dato);
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            string id,
            Vuelo modelo,
            string? rutaFrecuencia,
            string? aeronaveId)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var actual = await _context.Vuelos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (actual == null)
                return NotFound();

            // No se acepta un IdSql enviado desde el formulario.
            // Se conserva el identificador interno que ya tiene el documento.
            modelo.Id = actual.Id;
            modelo.IdSql = actual.IdSql;

            await AsignarDatosAsync(
                modelo, rutaFrecuencia, aeronaveId, actual);

            await PrepararListasAsync(
                rutaFrecuencia, aeronaveId, actual.Estado);

            ValidarVuelo(modelo);

            if (ModelState.IsValid
                && await ExisteVueloDuplicadoAsync(modelo, objectId))
            {
                ModelState.AddModelError(
                    "rutaFrecuencia",
                    "Ya existe otro vuelo con esa ruta, frecuencia y fecha.");
            }

            if (ModelState.IsValid
                && await AeronaveTieneCruceHorarioAsync(modelo, objectId))
            {
                ModelState.AddModelError(
                    "aeronaveId",
                    "La aeronave ya tiene otro vuelo en un horario que se cruza con el seleccionado.");
            }

            if (!ModelState.IsValid)
                return View(modelo);

            try
            {
                var resultado = await _context.Vuelos.ReplaceOneAsync(
                    x => x.Id == objectId,
                    modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Vuelo actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo actualizar el vuelo. Verifique la conexión con MongoDB.");

                await PrepararListasAsync(
                    rutaFrecuencia, aeronaveId, actual.Estado);

                return View(modelo);
            }
        }

        [Authorize(Roles = "Superusuario,Administrador")]
        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Vuelos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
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
                // Se mantiene la protección existente: no borrar vuelos
                // que ya tengan asignaciones registradas.
                bool tieneAsignaciones = await _context.Asignaciones
                    .Find(x => x.VueloId == objectId)
                    .Limit(1)
                    .AnyAsync();

                if (tieneAsignaciones)
                {
                    TempData["Error"] =
                        "No se puede eliminar este vuelo porque tiene asignaciones registradas.";
                    return RedirectToAction(nameof(Index));
                }

                var resultado = await _context.Vuelos
                    .DeleteOneAsync(x => x.Id == objectId);

                if (resultado.DeletedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Vuelo eliminado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                TempData["Error"] =
                    "No se pudo eliminar el vuelo. Verifique la conexión con MongoDB.";
                return RedirectToAction(nameof(Index));
            }
        }

        public static string NombreDia(int diaSemana)
        {
            return diaSemana switch
            {
                1 => "Lunes",
                2 => "Martes",
                3 => "Miércoles",
                4 => "Jueves",
                5 => "Viernes",
                6 => "Sábado",
                7 => "Domingo",
                _ => "Día no definido"
            };
        }
    }
}
