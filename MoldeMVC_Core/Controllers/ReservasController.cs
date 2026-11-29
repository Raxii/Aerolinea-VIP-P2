using System.Security.Claims;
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
    public class ReservasController : Controller
    {
        private readonly MongoDbContext _context;

        // Serializa las operaciones de reserva dentro de esta instancia de la aplicación.
        // La disponibilidad siempre vuelve a comprobarse en el servidor antes de guardar.
        private static readonly SemaphoreSlim BookingGate = new(1, 1);

        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        public ReservasController(MongoDbContext context)
        {
            _context = context;
        }

        private bool PuedeConsultarTodas() =>
            User.IsInRole("Superusuario") ||
            User.IsInRole("Administrador") ||
            User.IsInRole("Counter");

        private string UsuarioActual() =>
            User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

        private bool PuedeConsultarReserva(Reserva reserva)
        {
            if (PuedeConsultarTodas())
                return true;

            return User.IsInRole("Pasajero") &&
                   reserva.UsuarioId == UsuarioActual();
        }

        private async Task<List<Vuelo>> ObtenerVuelosReservablesAsync()
        {
            var vuelos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .SortBy(v => v.FechaOperacion)
                .ToListAsync();

            var hoyUtc = DateTime.UtcNow.Date;

            return vuelos
                .Where(v =>
                    v.FechaOperacion.Date >= hoyUtc &&
                    (v.Estado == "PROGRAMADO" || v.Estado == "CONFIRMADO") &&
                    v.Aeronave != null)
                .ToList();
        }

        private async Task<Aeronave?> ObtenerAeronaveRealAsync(Vuelo vuelo)
        {
            if (vuelo.Aeronave == null || vuelo.Aeronave.AeronaveId == ObjectId.Empty)
                return null;

            return await _context.Aeronaves
                .Find(a => a.Id == vuelo.Aeronave.AeronaveId)
                .FirstOrDefaultAsync();
        }

        private static bool VueloAdmiteReservas(Vuelo vuelo)
        {
            return (vuelo.Estado == "PROGRAMADO" || vuelo.Estado == "CONFIRMADO") &&
                   vuelo.FechaOperacion.Date >= DateTime.UtcNow.Date &&
                   vuelo.Aeronave != null;
        }

        private async Task<Dictionary<int, string>> ObtenerEstadosAsientosAsync(ObjectId vueloId)
        {
            var estadosQueOcupan = await _context.Catalogos
                .Find(c => c.Tipo == "EstadoAsignacion" && c.OcupaInventario == true)
                .Project(c => c.Codigo)
                .ToListAsync();

            if (estadosQueOcupan.Count == 0)
                throw new InvalidOperationException(
                    "No existen estados de asignación que ocupen inventario en la colección catalogos.");

            var filtro = Builders<Asignacion>.Filter.And(
                Builders<Asignacion>.Filter.Eq(a => a.VueloId, vueloId),
                Builders<Asignacion>.Filter.In(a => a.Estado, estadosQueOcupan));

            var asignaciones = await _context.Asignaciones.Find(filtro).ToListAsync();

            // Las reservas pendientes vencidas liberan sus asientos sin borrar documentos.
            var pendientes = asignaciones
                .Where(a => a.Estado == "PENDIENTE")
                .ToList();

            if (pendientes.Count > 0)
            {
                var reservaIds = pendientes.Select(a => a.ReservaId).Distinct().ToList();
                var reservas = await _context.Reservas
                    .Find(r => reservaIds.Contains(r.Id))
                    .ToListAsync();

                var vencidas = reservas.Where(r =>
                    r.Estado == "PENDIENTE" &&
                    r.FechaExpiracion.HasValue &&
                    r.FechaExpiracion.Value <= DateTime.UtcNow).ToList();

                foreach (var reserva in vencidas)
                {
                    await _context.Asignaciones.UpdateManyAsync(
                        a => a.ReservaId == reserva.Id && a.Estado == "PENDIENTE",
                        Builders<Asignacion>.Update.Set(a => a.Estado, "LIBERADA"));

                    await _context.Reservas.UpdateOneAsync(
                        r => r.Id == reserva.Id,
                        Builders<Reserva>.Update.Set(r => r.Estado, "EXPIRADA"));
                }

                var idsVencidos = vencidas.Select(r => r.Id).ToHashSet();
                asignaciones = asignaciones
                    .Where(a => !idsVencidos.Contains(a.ReservaId))
                    .ToList();
            }

            return asignaciones
                .GroupBy(a => a.NumeroAsiento)
                .ToDictionary(
                    g => g.Key,
                    g => g.Any(a => a.Estado == "CONFIRMADA") ? "OCUPADO" : "RESERVADO");
        }

        private async Task CargarFormularioAsync(
            string? vueloSeleccionado = null,
            List<int>? asientosSeleccionados = null,
            List<Pasajero>? pasajerosFormulario = null,
            List<string>? pasajerosSeleccionados = null)
        {
            ViewBag.Vuelos = await ObtenerVuelosReservablesAsync();
            ViewBag.PasajerosRegistrados = await _context.Pasajeros
                .Find(Builders<Pasajero>.Filter.Empty)
                .SortBy(p => p.Apellidos)
                .ThenBy(p => p.Nombres)
                .ToListAsync();
            ViewBag.TiposDocumento = await _context.Catalogos
                .Find(c => c.Tipo == "TipoDocumentoIdentidad")
                .SortBy(c => c.Descripcion)
                .ToListAsync();

            ViewBag.VueloSeleccionado = vueloSeleccionado ?? string.Empty;
            ViewBag.AsientosSeleccionadosJson = JsonSerializer.Serialize(
                asientosSeleccionados ?? new List<int>(), JsonOptions);
            ViewBag.PasajerosSeleccionadosJson = JsonSerializer.Serialize(
                pasajerosSeleccionados ?? new List<string>(), JsonOptions);
            ViewBag.PasajerosFormularioJson = JsonSerializer.Serialize(
                pasajerosFormulario ?? new List<Pasajero>(), JsonOptions);
        }

        // Cuando se elige un pasajero ya registrado, los campos del formulario
        // para crear un pasajero nuevo pueden llegar vacíos. Se eliminan únicamente
        // los errores de binding/validación de ese pasajero para no bloquear la reserva.
        private void LimpiarErroresPasajeroExistente(int indice)
        {
            string prefijo = $"pasajeros[{indice}]";

            var claves = ModelState.Keys
                .Where(k =>
                    string.Equals(k, prefijo, StringComparison.OrdinalIgnoreCase) ||
                    k.StartsWith(prefijo + ".", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var clave in claves)
                ModelState.Remove(clave);
        }

        private async Task<int> SiguienteIdReservaAsync()
        {
            int ultimo = await _context.Reservas
                .Find(Builders<Reserva>.Filter.Empty)
                .SortByDescending(r => r.IdSql)
                .Project(r => r.IdSql)
                .FirstOrDefaultAsync();
            return ultimo + 1;
        }

        private async Task<int> SiguienteIdPasajeroAsync()
        {
            int ultimo = await _context.Pasajeros
                .Find(Builders<Pasajero>.Filter.Empty)
                .SortByDescending(p => p.IdSql)
                .Project(p => p.IdSql)
                .FirstOrDefaultAsync();
            return ultimo + 1;
        }

        private async Task<int> SiguienteIdAsignacionAsync()
        {
            int ultimo = await _context.Asignaciones
                .Find(Builders<Asignacion>.Filter.Empty)
                .SortByDescending(a => a.IdSql)
                .Project(a => a.IdSql)
                .FirstOrDefaultAsync();
            return ultimo + 1;
        }

        // GET: Reservas
        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            if (!PuedeConsultarTodas() && !User.IsInRole("Pasajero"))
                return Forbid();

            var filtro = Builders<Reserva>.Filter.Empty;
            if (!PuedeConsultarTodas())
                filtro &= Builders<Reserva>.Filter.Eq(r => r.UsuarioId, UsuarioActual());

            var reservas = await _context.Reservas
                .Find(filtro)
                .SortByDescending(r => r.FechaCreacion)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                string termino = buscar.Trim();
                reservas = reservas.Where(r =>
                    (r.CodigoReserva ?? string.Empty).Contains(termino, StringComparison.OrdinalIgnoreCase) ||
                    r.Estado.Contains(termino, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            var reservaIds = reservas.Select(r => r.Id).ToList();
            var asignaciones = reservaIds.Count == 0
                ? new List<Asignacion>()
                : await _context.Asignaciones.Find(a => reservaIds.Contains(a.ReservaId)).ToListAsync();

            ViewBag.AsignacionesPorReserva = asignaciones
                .GroupBy(a => a.ReservaId.ToString())
                .ToDictionary(g => g.Key, g => g.ToList());
            ViewBag.Buscar = buscar;

            return View(reservas);
        }

        // GET: Reservas/Create
        [Authorize(Roles = "Superusuario,Administrador,Counter,Pasajero")]
        [HttpGet]
        public async Task<IActionResult> Create(string? vueloId)
        {
            await CargarFormularioAsync(vueloId);
            return View(new Reserva());
        }

        // GET: Reservas/MapaAsientos?vueloId=...
        [HttpGet]
        public async Task<IActionResult> MapaAsientos(string vueloId)
        {
            if (!ObjectId.TryParse(vueloId, out var vueloObjectId))
                return BadRequest(new { mensaje = "El vuelo seleccionado no es válido." });

            var vuelo = await _context.Vuelos
                .Find(v => v.Id == vueloObjectId)
                .FirstOrDefaultAsync();

            if (vuelo == null || !VueloAdmiteReservas(vuelo))
                return BadRequest(new { mensaje = "Este vuelo no admite nuevas reservas." });

            var aeronave = await ObtenerAeronaveRealAsync(vuelo);
            if (aeronave == null)
                return BadRequest(new { mensaje = "No se encontró la aeronave asociada al vuelo." });

            if (aeronave.Estado == "NO_DISPONIBLE")
                return BadRequest(new { mensaje = "La aeronave está marcada como no disponible." });

            var capacidad = vuelo.Aeronave?.CapacidadAsientos ?? aeronave.Modelo.CapacidadAsientos;
            if (capacidad <= 0 || capacidad > 7 || aeronave.Asientos == null ||
                aeronave.Asientos.Count == 0 || aeronave.Asientos.Count != capacidad)
            {
                return BadRequest(new
                {
                    mensaje = "La configuración de asientos de esta aeronave está incompleta o no coincide con su capacidad. Revisa el documento de aeronave en MongoDB."
                });
            }

            Dictionary<int, string> estados;
            try
            {
                estados = await ObtenerEstadosAsientosAsync(vuelo.Id);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { mensaje = ex.Message });
            }

            var asientos = aeronave.Asientos
                .OrderBy(a => a.Fila)
                .ThenBy(a => a.Lado == "I" ? 0 : 1)
                .ThenBy(a => a.NumeroAsiento)
                .Select(a => new
                {
                    numeroAsiento = a.NumeroAsiento,
                    codigo = a.Codigo,
                    fila = a.Fila,
                    lado = a.Lado,
                    ubicacion = a.Ubicacion,
                    estado = estados.TryGetValue(a.NumeroAsiento, out var estado)
                        ? estado : "DISPONIBLE"
                })
                .ToList();

            return Json(new
            {
                vuelo = new
                {
                    id = vuelo.Id.ToString(),
                    fecha = vuelo.FechaOperacion.ToString("dd/MM/yyyy"),
                    origen = vuelo.Ruta?.Origen?.CodigoIATA ?? "—",
                    destino = vuelo.Ruta?.Destino?.CodigoIATA ?? "—",
                    origenNombre = vuelo.Ruta?.Origen?.Nombre ?? "",
                    destinoNombre = vuelo.Ruta?.Destino?.Nombre ?? "",
                    horaSalida = HoraCorta(vuelo.Frecuencia?.HoraSalida),
                    horaLlegada = HoraCorta(vuelo.Frecuencia?.HoraLlegada),
                    matricula = vuelo.Aeronave?.Matricula ?? aeronave.Matricula,
                    modelo = vuelo.Aeronave?.Modelo ?? aeronave.Modelo.Nombre,
                    tarifa = vuelo.Ruta?.TarifaReferencial ?? 0
                },
                asientos
            });
        }

        // POST: Reservas/Create. Una reserva puede incluir de 1 a 7 pasajeros.
        [Authorize(Roles = "Superusuario,Administrador,Counter,Pasajero")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            string? vueloId,
            int cantidadPasajeros,
            List<Pasajero>? pasajeros,
            List<string>? pasajerosSeleccionados,
            List<int>? asientosSeleccionados)
        {
            pasajeros ??= new List<Pasajero>();
            pasajerosSeleccionados ??= new List<string>();
            asientosSeleccionados ??= new List<int>();

            if (!ObjectId.TryParse(vueloId, out var vueloObjectId))
                ModelState.AddModelError("vueloId", "Selecciona un vuelo válido.");

            if (cantidadPasajeros < 1 || cantidadPasajeros > 7)
                ModelState.AddModelError("cantidadPasajeros", "La cantidad debe estar entre 1 y 7 pasajeros.");

            if (pasajerosSeleccionados.Count != cantidadPasajeros)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "Selecciona un pasajero para cada asiento.");
            }

            if (asientosSeleccionados.Count != cantidadPasajeros)
                ModelState.AddModelError("asientosSeleccionados", "Selecciona exactamente un asiento por pasajero.");

            if (asientosSeleccionados.Distinct().Count() != asientosSeleccionados.Count)
                ModelState.AddModelError("asientosSeleccionados", "No puedes seleccionar el mismo asiento más de una vez.");

            if (string.IsNullOrWhiteSpace(UsuarioActual()))
                ModelState.AddModelError(string.Empty, "No se pudo identificar al usuario que realiza la reserva.");

            await BookingGate.WaitAsync();
            ObjectId reservaCreadaId = ObjectId.Empty;
            var pasajerosNuevos = new List<Pasajero>();
            bool pasajerosInsertados = false;

            try
            {
                Vuelo? vuelo = null;
                Aeronave? aeronave = null;
                Dictionary<int, string> estadosAsientos = new();

                if (ObjectId.TryParse(vueloId, out vueloObjectId))
                {
                    vuelo = await _context.Vuelos
                        .Find(v => v.Id == vueloObjectId)
                        .FirstOrDefaultAsync();

                    if (vuelo == null || !VueloAdmiteReservas(vuelo))
                        ModelState.AddModelError("vueloId", "El vuelo ya no está disponible para reservar.");
                    else
                    {
                        aeronave = await ObtenerAeronaveRealAsync(vuelo);
                        if (aeronave == null || aeronave.Estado == "NO_DISPONIBLE")
                            ModelState.AddModelError("vueloId", "No se encontró una aeronave disponible para este vuelo.");
                        else
                        {
                            int capacidad = vuelo.Aeronave?.CapacidadAsientos ?? aeronave.Modelo.CapacidadAsientos;
                            if (capacidad <= 0 || capacidad > 7 || aeronave.Asientos == null ||
                                aeronave.Asientos.Count != capacidad)
                                ModelState.AddModelError("vueloId", "La distribución de asientos de la aeronave no coincide con su capacidad.");
                            else
                            {
                                if (cantidadPasajeros > aeronave.Asientos.Count)
                                    ModelState.AddModelError("cantidadPasajeros", "La cantidad supera los asientos configurados en la aeronave.");

                                var numerosValidos = aeronave.Asientos.Select(a => a.NumeroAsiento).ToHashSet();
                                if (asientosSeleccionados.Any(n => !numerosValidos.Contains(n)))
                                    ModelState.AddModelError("asientosSeleccionados", "Uno o más asientos no pertenecen a la aeronave seleccionada.");

                                try
                                {
                                    estadosAsientos = await ObtenerEstadosAsientosAsync(vuelo.Id);
                                }
                                catch (InvalidOperationException ex)
                                {
                                    ModelState.AddModelError(string.Empty, ex.Message);
                                }

                                if (asientosSeleccionados.Any(n => estadosAsientos.ContainsKey(n)))
                                    ModelState.AddModelError("asientosSeleccionados", "Uno o más asientos acaban de ser reservados por otra persona. Actualiza el mapa y vuelve a elegir.");
                            }
                        }
                    }
                }

                // Resolver pasajeros existentes o validar los nuevos sin insertar todavía.
                var pasajerosResueltos = new List<Pasajero>();
                var personasRepetidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var tiposDocumento = await _context.Catalogos
                    .Find(c => c.Tipo == "TipoDocumentoIdentidad")
                    .ToListAsync();

                for (int i = 0; i < cantidadPasajeros && i < 7; i++)
                {
                    string seleccion = i < pasajerosSeleccionados.Count
                        ? pasajerosSeleccionados[i] : "NUEVO";

                    if (!string.Equals(seleccion, "NUEVO", StringComparison.OrdinalIgnoreCase))
                    {
                        // No exigir los datos de un pasajero nuevo cuando se reutiliza
                        // un pasajero que ya existe en MongoDB.
                        LimpiarErroresPasajeroExistente(i);

                        if (!ObjectId.TryParse(seleccion, out var pasajeroOid))
                        {
                            ModelState.AddModelError(string.Empty, $"El pasajero {i + 1} seleccionado no es válido.");
                            continue;
                        }

                        var existente = await _context.Pasajeros
                            .Find(p => p.Id == pasajeroOid)
                            .FirstOrDefaultAsync();

                        if (existente == null)
                        {
                            ModelState.AddModelError(string.Empty, $"No se encontró el pasajero {i + 1}.");
                            continue;
                        }

                        string llave = (existente.TipoDocumento?.Codigo ?? "") + ":" + existente.NumeroDocumento.Trim();
                        if (!personasRepetidas.Add(llave))
                            ModelState.AddModelError(string.Empty, "No puedes registrar dos veces al mismo pasajero en una reserva.");

                        pasajerosResueltos.Add(existente);
                        continue;
                    }

                    if (i >= pasajeros.Count)
                    {
                        ModelState.AddModelError(string.Empty, $"Faltan los datos del pasajero {i + 1}.");
                        continue;
                    }

                    var nuevo = pasajeros[i];
                    nuevo.NumeroDocumento = (nuevo.NumeroDocumento ?? string.Empty).Trim();
                    nuevo.Nombres = (nuevo.Nombres ?? string.Empty).Trim();
                    nuevo.Apellidos = (nuevo.Apellidos ?? string.Empty).Trim();
                    nuevo.Correo = string.IsNullOrWhiteSpace(nuevo.Correo) ? null : nuevo.Correo.Trim();
                    nuevo.Telefono = string.IsNullOrWhiteSpace(nuevo.Telefono) ? null : nuevo.Telefono.Trim();

                    string codigoTipo = nuevo.TipoDocumento?.Codigo ?? string.Empty;
                    var tipoEncontrado = tiposDocumento.FirstOrDefault(t => t.Codigo == codigoTipo);

                    if (tipoEncontrado == null)
                        ModelState.AddModelError($"pasajeros[{i}].TipoDocumento.Codigo", $"Selecciona el tipo de documento del pasajero {i + 1}.");
                    if (string.IsNullOrWhiteSpace(nuevo.NumeroDocumento))
                        ModelState.AddModelError($"pasajeros[{i}].NumeroDocumento", $"Ingresa el documento del pasajero {i + 1}.");
                    if (string.IsNullOrWhiteSpace(nuevo.Nombres))
                        ModelState.AddModelError($"pasajeros[{i}].Nombres", $"Ingresa los nombres del pasajero {i + 1}.");
                    if (string.IsNullOrWhiteSpace(nuevo.Apellidos))
                        ModelState.AddModelError($"pasajeros[{i}].Apellidos", $"Ingresa los apellidos del pasajero {i + 1}.");
                    if (nuevo.FechaNacimiento.HasValue && nuevo.FechaNacimiento.Value.Date > DateTime.UtcNow.Date)
                        ModelState.AddModelError($"pasajeros[{i}].FechaNacimiento", "La fecha de nacimiento no puede ser futura.");

                    if (tipoEncontrado != null)
                        nuevo.TipoDocumento = new TipoDocumentoPasajero
                        {
                            Codigo = tipoEncontrado.Codigo,
                            Descripcion = tipoEncontrado.Descripcion
                        };

                    if (!string.IsNullOrWhiteSpace(nuevo.NumeroDocumento) && tipoEncontrado != null)
                    {
                        string llave = tipoEncontrado.Codigo + ":" + nuevo.NumeroDocumento;
                        if (!personasRepetidas.Add(llave))
                            ModelState.AddModelError($"pasajeros[{i}].NumeroDocumento", "El documento está repetido dentro de esta reserva.");

                        bool yaExiste = await _context.Pasajeros
                            .Find(p => p.NumeroDocumento == nuevo.NumeroDocumento && p.TipoDocumento.Codigo == tipoEncontrado.Codigo)
                            .Limit(1)
                            .AnyAsync();

                        if (yaExiste)
                            ModelState.AddModelError($"pasajeros[{i}].NumeroDocumento", "Este pasajero ya está registrado. Selecciónalo en la lista de pasajeros existentes.");
                    }

                    nuevo.Id = ObjectId.GenerateNewId();
                    nuevo.FechaRegistro = DateTime.UtcNow;
                    pasajerosNuevos.Add(nuevo);
                    pasajerosResueltos.Add(nuevo);
                }

                if (pasajerosResueltos.Count != cantidadPasajeros)
                    ModelState.AddModelError(string.Empty, "No se pudieron validar todos los pasajeros.");

                if (!ModelState.IsValid || vuelo == null || aeronave == null)
                {
                    await CargarFormularioAsync(vueloId, asientosSeleccionados, pasajeros, pasajerosSeleccionados);
                    return View(new Reserva());
                }

                // Asignar IdSql consecutivos a los nuevos pasajeros, sin crear colecciones ni contadores.
                int siguientePasajeroId = await SiguienteIdPasajeroAsync();
                foreach (var pasajero in pasajerosNuevos)
                    pasajero.IdSql = siguientePasajeroId++;

                if (pasajerosNuevos.Count > 0)
                {
                    pasajerosInsertados = true;
                    await _context.Pasajeros.InsertManyAsync(pasajerosNuevos);
                }

                var reserva = new Reserva
                {
                    Id = ObjectId.GenerateNewId(),
                    IdSql = await SiguienteIdReservaAsync(),
                    CodigoReserva = "RV-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
                    UsuarioId = UsuarioActual(),
                    FechaCreacion = DateTime.UtcNow,
                    FechaExpiracion = DateTime.UtcNow.AddMinutes(20),
                    Estado = "PENDIENTE"
                };

                reservaCreadaId = reserva.Id;
                await _context.Reservas.InsertOneAsync(reserva);

                int siguienteAsignacionId = await SiguienteIdAsignacionAsync();
                var asignacionesNuevas = new List<Asignacion>();

                for (int i = 0; i < cantidadPasajeros; i++)
                {
                    asignacionesNuevas.Add(new Asignacion
                    {
                        Id = ObjectId.GenerateNewId(),
                        IdSql = siguienteAsignacionId++,
                        ReservaId = reserva.Id,
                        PasajeroId = pasajerosResueltos[i].Id,
                        VueloId = vuelo.Id,
                        NumeroAsiento = asientosSeleccionados[i],
                        ImporteTramo = vuelo.Ruta.TarifaReferencial,
                        Estado = "PENDIENTE",
                        FechaAsignacion = DateTime.UtcNow,
                        CheckIn = null
                    });
                }

                await _context.Asignaciones.InsertManyAsync(asignacionesNuevas);

                TempData["Mensaje"] = $"Reserva {reserva.CodigoReserva} creada. Se reservaron {cantidadPasajeros} asiento(s) durante 20 minutos, pendientes de compra.";
                return RedirectToAction(nameof(Details), new { id = reserva.Id.ToString() });
            }
            catch (MongoException)
            {
                // Compensación para no dejar una reserva sin sus asignaciones.
                if (reservaCreadaId != ObjectId.Empty)
                {
                    try
                    {
                        await _context.Asignaciones.DeleteManyAsync(a => a.ReservaId == reservaCreadaId);
                        await _context.Reservas.DeleteOneAsync(r => r.Id == reservaCreadaId);
                    }
                    catch { /* Se conserva el error original para mostrarlo al usuario. */ }
                }

                if (pasajerosInsertados && pasajerosNuevos.Count > 0)
                {
                    try
                    {
                        var idsNuevos = pasajerosNuevos.Select(p => p.Id).ToList();
                        await _context.Pasajeros.DeleteManyAsync(p => idsNuevos.Contains(p.Id));
                    }
                    catch { /* Limpieza de mejor esfuerzo; no altera la estructura de MongoDB. */ }
                }

                ModelState.AddModelError(string.Empty, "MongoDB no pudo completar la reserva. No se confirmó la operación; revisa los datos e inténtalo nuevamente.");
                await CargarFormularioAsync(vueloId, asientosSeleccionados, pasajeros, pasajerosSeleccionados);
                return View(new Reserva());
            }
            finally
            {
                BookingGate.Release();
            }
        }

        // GET: Reservas/Details/{id}
        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var reserva = await _context.Reservas
                .Find(r => r.Id == oid)
                .FirstOrDefaultAsync();

            if (reserva == null)
                return NotFound();

            if (!PuedeConsultarReserva(reserva))
                return Forbid();

            var asignaciones = await _context.Asignaciones
                .Find(a => a.ReservaId == reserva.Id)
                .SortBy(a => a.NumeroAsiento)
                .ToListAsync();

            var pasajerosIds = asignaciones.Select(a => a.PasajeroId).Distinct().ToList();
            var pasajeros = pasajerosIds.Count == 0
                ? new List<Pasajero>()
                : await _context.Pasajeros.Find(p => pasajerosIds.Contains(p.Id)).ToListAsync();

            var vuelosIds = asignaciones.Select(a => a.VueloId).Distinct().ToList();
            var vuelos = vuelosIds.Count == 0
                ? new List<Vuelo>()
                : await _context.Vuelos.Find(v => vuelosIds.Contains(v.Id)).ToListAsync();

            ViewBag.Asignaciones = asignaciones;
            ViewBag.Pasajeros = pasajeros.ToDictionary(p => p.Id.ToString(), p => p);
            ViewBag.Vuelo = vuelos.FirstOrDefault();
            ViewBag.Aeronave = vuelos.FirstOrDefault() == null
                ? null
                : await ObtenerAeronaveRealAsync(vuelos.First());
            ViewBag.Total = asignaciones.Sum(a => a.ImporteTramo);

            return View(reserva);
        }

        // Cancelación lógica: se conservan los documentos y se liberan las plazas pendientes.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancelar(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var reserva = await _context.Reservas
                .Find(r => r.Id == oid)
                .FirstOrDefaultAsync();

            if (reserva == null)
                return NotFound();

            if (!PuedeConsultarReserva(reserva))
                return Forbid();

            if (reserva.Estado != "PENDIENTE")
            {
                TempData["Error"] = "Solo se pueden cancelar reservas pendientes de compra.";
                return RedirectToAction(nameof(Details), new { id });
            }

            await BookingGate.WaitAsync();
            try
            {
                await _context.Asignaciones.UpdateManyAsync(
                    a => a.ReservaId == reserva.Id && a.Estado == "PENDIENTE",
                    Builders<Asignacion>.Update.Set(a => a.Estado, "CANCELADA"));

                await _context.Reservas.UpdateOneAsync(
                    r => r.Id == reserva.Id,
                    Builders<Reserva>.Update.Set(r => r.Estado, "CANCELADA"));

                TempData["Mensaje"] = "Reserva cancelada. Los asientos pendientes quedaron disponibles nuevamente.";
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se pudo cancelar la reserva en MongoDB.";
            }
            finally
            {
                BookingGate.Release();
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        private static string HoraCorta(string? hora)
        {
            if (string.IsNullOrWhiteSpace(hora))
                return "--:--";

            return hora.Length >= 5 ? hora[..5] : hora;
        }
    }
}
