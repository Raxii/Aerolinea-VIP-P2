using MoldeMVC_Core.Utilitarios.ReglasNegocio;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize]
    public class AsignacionesController : Controller
    {
        private readonly MongoDbContext _context;

        public AsignacionesController(MongoDbContext context)
        {
            _context = context;
        }

        // =====================================================
        // PERMISOS
        // =====================================================

        private bool PuedeGestionar()
        {
            return User.IsInRole("Superusuario")
                || User.IsInRole("Administrador")
                || User.IsInRole("Counter");
        }

        private string UsuarioActual()
        {
            return User.FindFirstValue(
                ClaimTypes.NameIdentifier) ?? string.Empty;
        }

        private async Task<bool> PuedeConsultarReservaAsync(
            ObjectId reservaId)
        {
            if (PuedeGestionar())
                return true;

            if (!User.IsInRole("Pasajero"))
                return false;

            var reserva = await _context.Reservas
                .Find(x => x.Id == reservaId)
                .FirstOrDefaultAsync();

            return reserva != null &&
                   reserva.UsuarioId == UsuarioActual();
        }

        // =====================================================
        // ESTADOS QUE OCUPAN INVENTARIO
        // =====================================================

        private async Task<List<string>>
            ObtenerEstadosQueOcupanInventarioAsync()
        {
            return await _context.Catalogos
                .Find(x =>
                    x.Tipo == "EstadoAsignacion" &&
                    x.OcupaInventario == true)
                .Project(x => x.Codigo)
                .ToListAsync();
        }

        // =====================================================
        // VALIDAR REFERENCIAS
        // =====================================================

        private async Task<bool> AsignarReferenciasAsync(
            Asignacion modelo,
            string? reservaId,
            string? pasajeroId,
            string? vueloId)
        {
            bool correcto = true;

            if (!ObjectId.TryParse(reservaId, out var reservaOid))
            {
                ModelState.AddModelError(
                    "reservaId",
                    "El identificador de reserva no es válido.");

                correcto = false;
            }
            else
            {
                modelo.ReservaId = reservaOid;

                var reserva = await _context.Reservas
                    .Find(x => x.Id == reservaOid)
                    .FirstOrDefaultAsync();

                if (reserva == null)
                {
                    ModelState.AddModelError(
                        "reservaId",
                        "La reserva seleccionada no existe.");

                    correcto = false;
                }
                else
                {
                    if (reserva.Estado != "PENDIENTE")
                    {
                        ModelState.AddModelError(
                            "reservaId",
                            "La reserva no está disponible para nuevas asignaciones.");

                        correcto = false;
                    }

                    if (!PuedeGestionar() &&
                        reserva.UsuarioId != UsuarioActual())
                    {
                        ModelState.AddModelError(
                            "reservaId",
                            "No puede utilizar una reserva de otro usuario.");

                        correcto = false;
                    }
                }
            }

            if (!ObjectId.TryParse(pasajeroId, out var pasajeroOid))
            {
                ModelState.AddModelError(
                    "pasajeroId",
                    "El identificador del pasajero no es válido.");

                correcto = false;
            }
            else
            {
                modelo.PasajeroId = pasajeroOid;

                var pasajero = await _context.Pasajeros
                    .Find(x => x.Id == pasajeroOid)
                    .FirstOrDefaultAsync();

                if (pasajero == null)
                {
                    ModelState.AddModelError(
                        "pasajeroId",
                        "El pasajero seleccionado no existe.");

                    correcto = false;
                }
            }

            if (!ObjectId.TryParse(vueloId, out var vueloOid))
            {
                ModelState.AddModelError(
                    "vueloId",
                    "El identificador del vuelo no es válido.");

                correcto = false;
            }
            else
            {
                modelo.VueloId = vueloOid;

                var vuelo = await _context.Vuelos
                    .Find(x => x.Id == vueloOid)
                    .FirstOrDefaultAsync();

                if (vuelo == null)
                {
                    ModelState.AddModelError(
                        "vueloId",
                        "El vuelo seleccionado no existe.");

                    correcto = false;
                }
                else
                {
                    if (vuelo.Estado != "PROGRAMADO" &&
                        vuelo.Estado != "CONFIRMADO")
                    {
                        ModelState.AddModelError(
                            "vueloId",
                            "El vuelo no está disponible para asignaciones.");

                        correcto = false;
                    }

                    if (vuelo.FechaOperacion <= DateTime.Now)
                    {
                        ModelState.AddModelError(
                            "vueloId",
                            "No se pueden asignar asientos a vuelos cuya fecha ya pasó.");

                        correcto = false;
                    }

                    // La tarifa se obtiene del vuelo.
                    // No se acepta un importe enviado libremente por el formulario.
                    modelo.ImporteTramo = ReglasCompras.TarifaAcademica(
                        vuelo.Ruta.Origen?.CodigoIATA, vuelo.Ruta.Destino?.CodigoIATA,
                        vuelo.Ruta.TarifaReferencial);
                }
            }

            return correcto;
        }

        // =====================================================
        // VALIDAR DISPONIBILIDAD DEL ASIENTO
        // =====================================================

        private async Task<bool> ValidarAsientoAsync(
            Asignacion modelo,
            ObjectId? asignacionActual = null)
        {
            if (modelo.NumeroAsiento < 1 ||
                modelo.NumeroAsiento > 7)
            {
                ModelState.AddModelError(
                    nameof(modelo.NumeroAsiento),
                    "El número de asiento debe estar entre 1 y 7.");

                return false;
            }

            if (modelo.ImporteTramo <= 0)
            {
                ModelState.AddModelError(
                    nameof(modelo.ImporteTramo),
                    "El importe del tramo debe ser mayor que cero.");

                return false;
            }

            var vuelo = await _context.Vuelos
                .Find(x => x.Id == modelo.VueloId)
                .FirstOrDefaultAsync();

            if (vuelo == null)
                return false;

            int capacidad = vuelo.Aeronave?.CapacidadAsientos ?? 0;

            if (capacidad <= 0 || capacidad > 7)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "El vuelo no tiene una aeronave con capacidad válida.");

                return false;
            }

            if (modelo.NumeroAsiento > capacidad)
            {
                ModelState.AddModelError(
                    nameof(modelo.NumeroAsiento),
                    "El asiento supera la capacidad de la aeronave.");

                return false;
            }

            var estados = await ObtenerEstadosQueOcupanInventarioAsync();

            if (estados.Count == 0)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No existen estados de asignación configurados para controlar el inventario.");

                return false;
            }

            var filtro = Builders<Asignacion>.Filter.And(
                Builders<Asignacion>.Filter.Eq(
                    x => x.VueloId,
                    modelo.VueloId),

                Builders<Asignacion>.Filter.Eq(
                    x => x.NumeroAsiento,
                    modelo.NumeroAsiento),

                Builders<Asignacion>.Filter.In(
                    x => x.Estado,
                    estados)
            );

            if (asignacionActual.HasValue)
            {
                filtro &= Builders<Asignacion>.Filter.Ne(
                    x => x.Id,
                    asignacionActual.Value);
            }

            bool ocupado = await _context.Asignaciones
                .Find(filtro)
                .Limit(1)
                .AnyAsync();

            if (ocupado)
            {
                ModelState.AddModelError(
                    nameof(modelo.NumeroAsiento),
                    "Este asiento ya está reservado u ocupado para el vuelo seleccionado.");

                return false;
            }

            return true;
        }

        // =====================================================
        // PASAJERO REPETIDO EN EL VUELO (RF-017)
        // =====================================================

        private async Task<bool> ValidarPasajeroEnVueloAsync(
            Asignacion modelo,
            ObjectId? asignacionActual = null)
        {
            var estados = await ObtenerEstadosQueOcupanInventarioAsync();

            var filtro = Builders<Asignacion>.Filter.And(
                Builders<Asignacion>.Filter.Eq(x => x.VueloId, modelo.VueloId),
                Builders<Asignacion>.Filter.Eq(x => x.PasajeroId, modelo.PasajeroId),
                Builders<Asignacion>.Filter.In(x => x.Estado, estados));

            if (asignacionActual.HasValue)
            {
                filtro &= Builders<Asignacion>.Filter.Ne(
                    x => x.Id,
                    asignacionActual.Value);
            }

            bool repetido = await _context.Asignaciones
                .Find(filtro)
                .Limit(1)
                .AnyAsync();

            if (repetido)
            {
                ModelState.AddModelError(
                    "pasajeroId",
                    "Este pasajero ya tiene un asiento asignado en el vuelo seleccionado.");

                return false;
            }

            return true;
        }

        // =====================================================
        // IDSQL AUTOMÁTICO
        // =====================================================

        private async Task<int> SiguienteIdAsignacionAsync()
        {
            int ultimo = await _context.Asignaciones
                .Find(Builders<Asignacion>.Filter.Empty)
                .SortByDescending(x => x.IdSql)
                .Project(x => x.IdSql)
                .FirstOrDefaultAsync();

            return ultimo + 1;
        }

        // Datos que el usuario nunca escribe: se generan o se validan en el servidor.
        // Se quitan antes de validar las referencias para conservar sus mensajes.
        private void LimpiarCamposDelServidor()
        {
            foreach (var clave in new[]
            {
                nameof(Asignacion.Id),
                nameof(Asignacion.IdSql),
                nameof(Asignacion.ReservaId),
                nameof(Asignacion.PasajeroId),
                nameof(Asignacion.VueloId),
                nameof(Asignacion.ImporteTramo),
                nameof(Asignacion.Estado),
                nameof(Asignacion.FechaAsignacion),
                nameof(Asignacion.CheckIn)
            })
            {
                ModelState.Remove(clave);
            }
        }

        // =====================================================
        // LISTAS PARA LOS FORMULARIOS
        // =====================================================

        private async Task PrepararListasAsync(
            string? reservaId = null,
            string? pasajeroId = null,
            string? vueloId = null)
        {
            var filtroReservas = Builders<Reserva>.Filter.Eq(
                x => x.Estado, "PENDIENTE");

            // Un pasajero solo ve sus propias reservas.
            if (!PuedeGestionar())
            {
                filtroReservas &= Builders<Reserva>.Filter.Eq(
                    x => x.UsuarioId, UsuarioActual());
            }

            var reservas = await _context.Reservas
                .Find(filtroReservas)
                .SortByDescending(x => x.FechaCreacion)
                .ToListAsync();

            List<Pasajero> pasajeros;

            if (PuedeGestionar())
            {
                pasajeros = await _context.Pasajeros
                    .Find(Builders<Pasajero>.Filter.Empty)
                    .SortBy(x => x.Apellidos)
                    .ThenBy(x => x.Nombres)
                    .ToListAsync();
            }
            else
            {
                // Privacidad: el pasajero solo ve a las personas de sus reservas.
                string usuarioId = UsuarioActual();

                var reservasPropias = await _context.Reservas
                    .Find(x => x.UsuarioId == usuarioId)
                    .Project(x => x.Id)
                    .ToListAsync();

                var pasajerosPropios = reservasPropias.Count == 0
                    ? new List<ObjectId>()
                    : await _context.Asignaciones
                        .Find(Builders<Asignacion>.Filter.In(x => x.ReservaId, reservasPropias))
                        .Project(x => x.PasajeroId)
                        .ToListAsync();

                pasajeros = pasajerosPropios.Count == 0
                    ? new List<Pasajero>()
                    : await _context.Pasajeros
                        .Find(Builders<Pasajero>.Filter.In(x => x.Id, pasajerosPropios.Distinct()))
                        .SortBy(x => x.Apellidos)
                        .ThenBy(x => x.Nombres)
                        .ToListAsync();
            }

            // Mismas condiciones que valida AsignarReferenciasAsync.
            var vuelos = await _context.Vuelos
                .Find(x => (x.Estado == "PROGRAMADO" || x.Estado == "CONFIRMADO")
                    && x.Aeronave != null)
                .SortBy(x => x.FechaOperacion)
                .ToListAsync();

            ViewBag.Reservas = reservas;
            ViewBag.Pasajeros = pasajeros;
            ViewBag.Vuelos = vuelos
                .Where(x => x.FechaOperacion > DateTime.Now)
                .ToList();

            ViewBag.ReservaId = reservaId ?? string.Empty;
            ViewBag.PasajeroId = pasajeroId ?? string.Empty;
            ViewBag.VueloId = vueloId ?? string.Empty;
        }

        // =====================================================
        // NOMBRES PARA MOSTRAR (en lugar de ObjectId)
        // =====================================================

        private async Task CargarReferenciasAsync(IEnumerable<Asignacion> asignaciones)
        {
            var lista = asignaciones.ToList();

            var reservaIds = lista.Select(x => x.ReservaId).Distinct().ToList();
            var pasajeroIds = lista.Select(x => x.PasajeroId).Distinct().ToList();
            var vueloIds = lista.Select(x => x.VueloId).Distinct().ToList();

            var reservas = reservaIds.Count == 0
                ? new List<Reserva>()
                : await _context.Reservas
                    .Find(Builders<Reserva>.Filter.In(x => x.Id, reservaIds))
                    .ToListAsync();

            var pasajeros = pasajeroIds.Count == 0
                ? new List<Pasajero>()
                : await _context.Pasajeros
                    .Find(Builders<Pasajero>.Filter.In(x => x.Id, pasajeroIds))
                    .ToListAsync();

            var vuelos = vueloIds.Count == 0
                ? new List<Vuelo>()
                : await _context.Vuelos
                    .Find(Builders<Vuelo>.Filter.In(x => x.Id, vueloIds))
                    .ToListAsync();

            var aeronaveIds = vuelos
                .Where(x => x.Aeronave != null)
                .Select(x => x.Aeronave!.AeronaveId)
                .Distinct()
                .ToList();

            var aeronaves = aeronaveIds.Count == 0
                ? new List<Aeronave>()
                : await _context.Aeronaves
                    .Find(Builders<Aeronave>.Filter.In(x => x.Id, aeronaveIds))
                    .ToListAsync();

            ViewBag.ReservasRef = reservas.ToDictionary(x => x.Id.ToString());
            ViewBag.PasajerosRef = pasajeros.ToDictionary(x => x.Id.ToString());
            ViewBag.VuelosRef = vuelos.ToDictionary(x => x.Id.ToString());
            ViewBag.AeronavesRef = aeronaves.ToDictionary(x => x.Id.ToString());
        }

        // =====================================================
        // INDEX
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            if (!PuedeGestionar() &&
                !User.IsInRole("Pasajero"))
                return Forbid();

            List<Asignacion> datos;

            if (PuedeGestionar())
            {
                datos = await _context.Asignaciones
                    .Find(Builders<Asignacion>.Filter.Empty)
                    .SortByDescending(x => x.FechaAsignacion)
                    .ToListAsync();
            }
            else
            {
                string usuarioId = UsuarioActual();

                var reservas = await _context.Reservas
                    .Find(x => x.UsuarioId == usuarioId)
                    .Project(x => x.Id)
                    .ToListAsync();

                if (reservas.Count == 0)
                    datos = new List<Asignacion>();
                else
                    datos = await _context.Asignaciones
                        .Find(x => reservas.Contains(x.ReservaId))
                        .SortByDescending(x => x.FechaAsignacion)
                        .ToListAsync();
            }

            await CargarReferenciasAsync(datos);

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                var reservasRef = ViewBag.ReservasRef as Dictionary<string, Reserva>
                    ?? new Dictionary<string, Reserva>();
                var pasajerosRef = ViewBag.PasajerosRef as Dictionary<string, Pasajero>
                    ?? new Dictionary<string, Pasajero>();
                var vuelosRef = ViewBag.VuelosRef as Dictionary<string, Vuelo>
                    ?? new Dictionary<string, Vuelo>();

                datos = datos.Where(x =>
                    x.Estado.Contains(
                        buscar,
                        StringComparison.OrdinalIgnoreCase)

                    || (reservasRef.TryGetValue(x.ReservaId.ToString(), out var r)
                        && (r.CodigoReserva ?? "").Contains(
                            buscar, StringComparison.OrdinalIgnoreCase))

                    || (pasajerosRef.TryGetValue(x.PasajeroId.ToString(), out var p)
                        && ($"{p.Nombres} {p.Apellidos} {p.NumeroDocumento}").Contains(
                            buscar, StringComparison.OrdinalIgnoreCase))

                    || (vuelosRef.TryGetValue(x.VueloId.ToString(), out var v)
                        && ($"{v.Ruta?.Origen?.CodigoIATA} {v.Ruta?.Destino?.CodigoIATA} {v.FechaOperacion:dd/MM/yyyy}").Contains(
                            buscar, StringComparison.OrdinalIgnoreCase))
                ).ToList();
            }

            ViewBag.Buscar = buscar;

            return View(datos);
        }

        // =====================================================
        // DETAILS
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var dato = await _context.Asignaciones
                .Find(x => x.Id == oid)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            if (!await PuedeConsultarReservaAsync(dato.ReservaId))
                return Forbid();

            await CargarReferenciasAsync(new[] { dato });
            return View(dato);
        }

        // =====================================================
        // CREATE - GET
        // =====================================================

        [Authorize(Roles =
            "Superusuario,Administrador,Counter,Pasajero")]
        [HttpGet]
        public async Task<IActionResult> Create(string? reservaId)
        {
            // Permite llegar desde una reserva con la reserva ya seleccionada.
            await PrepararListasAsync(reservaId);

            return View(new Asignacion
            {
                FechaAsignacion = DateTime.UtcNow,
                Estado = "PENDIENTE",
                CheckIn = null
            });
        }

        // =====================================================
        // CREATE - POST
        // =====================================================

        [Authorize(Roles =
            "Superusuario,Administrador,Counter,Pasajero")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            Asignacion modelo,
            string? reservaId,
            string? pasajeroId,
            string? vueloId)
        {
            LimpiarCamposDelServidor();

            await AsignarReferenciasAsync(
                modelo,
                reservaId,
                pasajeroId,
                vueloId);

            // El estado inicial nunca se recibe libremente
            // desde el formulario.
            modelo.Estado = "PENDIENTE";

            // El check-in se realiza en su proceso correspondiente.
            modelo.CheckIn = null;

            if (ModelState.IsValid)
                await ValidarAsientoAsync(modelo);

            if (ModelState.IsValid)
                await ValidarPasajeroEnVueloAsync(modelo);

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync(reservaId, pasajeroId, vueloId);
                return View(modelo);
            }

            try
            {
                modelo.Id = ObjectId.GenerateNewId();

                // El código de registro se genera; nunca lo escribe el usuario.
                modelo.IdSql = await SiguienteIdAsignacionAsync();

                modelo.FechaAsignacion = DateTime.UtcNow;

                await _context.Asignaciones.InsertOneAsync(modelo);

                TempData["Mensaje"] =
                    "Asignación creada correctamente. El asiento quedó reservado y pendiente de pago.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo guardar la asignación. Inténtalo nuevamente.");

                await PrepararListasAsync(reservaId, pasajeroId, vueloId);
                return View(modelo);
            }
        }

        // =====================================================
        // EDIT - GET
        // =====================================================

        [Authorize(Roles =
            "Superusuario,Administrador,Counter")]
        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var dato = await _context.Asignaciones
                .Find(x => x.Id == oid)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            // No modificar asignaciones confirmadas.
            if (dato.Estado != "PENDIENTE")
            {
                TempData["Mensaje"] =
                    "Solo se pueden editar asignaciones pendientes.";

                return RedirectToAction(nameof(Index));
            }

            await PrepararListasAsync(
                dato.ReservaId.ToString(),
                dato.PasajeroId.ToString(),
                dato.VueloId.ToString());

            return View(dato);
        }

        // =====================================================
        // EDIT - POST
        // =====================================================

        [Authorize(Roles =
            "Superusuario,Administrador,Counter")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            string id,
            Asignacion modelo,
            string? reservaId,
            string? pasajeroId,
            string? vueloId)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var original = await _context.Asignaciones
                .Find(x => x.Id == oid)
                .FirstOrDefaultAsync();

            if (original == null)
                return NotFound();

            if (original.Estado != "PENDIENTE")
            {
                TempData["Mensaje"] =
                    "No se puede modificar una asignación que ya no está pendiente.";

                return RedirectToAction(nameof(Index));
            }

            LimpiarCamposDelServidor();

            modelo.Id = oid;
            modelo.IdSql = original.IdSql;
            modelo.Estado = "PENDIENTE";
            modelo.CheckIn = null;
            modelo.FechaAsignacion = original.FechaAsignacion;

            await AsignarReferenciasAsync(
                modelo,
                reservaId,
                pasajeroId,
                vueloId);

            if (ModelState.IsValid)
                await ValidarAsientoAsync(modelo, oid);

            if (ModelState.IsValid)
                await ValidarPasajeroEnVueloAsync(modelo, oid);

            if (!ModelState.IsValid)
            {
                await PrepararListasAsync(reservaId, pasajeroId, vueloId);
                return View(modelo);
            }

            try
            {
                var resultado = await _context.Asignaciones
                    .ReplaceOneAsync(
                        x => x.Id == oid,
                        modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] =
                    "Asignación actualizada correctamente.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(
                    string.Empty,
                    "No se pudo actualizar la asignación.");

                await PrepararListasAsync(reservaId, pasajeroId, vueloId);
                return View(modelo);
            }
        }

        // =====================================================
        // DELETE - GET
        // =====================================================

        [Authorize(Roles =
            "Superusuario,Administrador,Counter,Pasajero")]
        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var dato = await _context.Asignaciones
                .Find(x => x.Id == oid)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            if (!await PuedeConsultarReservaAsync(dato.ReservaId))
                return Forbid();

            if (dato.Estado != "PENDIENTE")
            {
                TempData["Mensaje"] =
                    "Solo se pueden cancelar asignaciones pendientes.";

                return RedirectToAction(nameof(Index));
            }

            await CargarReferenciasAsync(new[] { dato });
            return View(dato);
        }

        // =====================================================
        // DELETE - POST
        // CANCELACIÓN LÓGICA
        // =====================================================

        [Authorize(Roles =
            "Superusuario,Administrador,Counter,Pasajero")]
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var dato = await _context.Asignaciones
                .Find(x => x.Id == oid)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            if (!await PuedeConsultarReservaAsync(dato.ReservaId))
                return Forbid();

            if (dato.Estado != "PENDIENTE")
            {
                TempData["Mensaje"] =
                    "No se puede cancelar una asignación que ya no está pendiente.";

                return RedirectToAction(nameof(Index));
            }

            try
            {
                // No eliminamos físicamente el documento.
                // CANCELADA libera el asiento y conserva el historial.

                var filtro = Builders<Asignacion>.Filter.And(
                    Builders<Asignacion>.Filter.Eq(
                        x => x.Id, oid),

                    Builders<Asignacion>.Filter.Eq(
                        x => x.Estado, "PENDIENTE")
                );

                var actualizacion =
                    Builders<Asignacion>.Update
                        .Set(x => x.Estado, "CANCELADA")
                        .Set(x => x.CheckIn, null);

                var resultado = await _context.Asignaciones
                    .UpdateOneAsync(filtro, actualizacion);

                if (resultado.ModifiedCount == 0)
                {
                    TempData["Mensaje"] =
                        "La asignación cambió de estado y no pudo cancelarse.";

                    return RedirectToAction(nameof(Index));
                }

                TempData["Mensaje"] =
                    "Asignación cancelada. El asiento vuelve a estar disponible.";

                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                TempData["Mensaje"] =
                    "No se pudo cancelar la asignación.";

                return RedirectToAction(nameof(Index));
            }
        }
    }
}
