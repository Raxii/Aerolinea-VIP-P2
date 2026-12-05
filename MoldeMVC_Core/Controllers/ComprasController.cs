using MoldeMVC_Core.Utilitarios.ReglasNegocio;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    // Compras, pagos simulados y comprobantes (MOD-06 y MOD-08, pantallas 11, 12 y 16).
    // Flujo: Reserva PENDIENTE → resumen → pago simulado → reserva y asignaciones
    // CONFIRMADAS → comprobantes CONFIRMACION y FACTURA.
    // El pago es exclusivamente simulado: no se guarda el número de tarjeta,
    // solo sus últimos cuatro dígitos.
    [Authorize]
    public class ComprasController : Controller
    {
        private const string EstadoPendiente = "PENDIENTE";
        private const string EstadoPagada = "PAGADA";
        private const string EstadoAnulada = "ANULADA";
        private const string EstadoConfirmada = "CONFIRMADA";
        private const string ReservaExpirada = "EXPIRADA";
        private const string AsignacionLiberada = "LIBERADA";
        private const string PagoAprobado = "APROBADO";
        private const string PagoRechazado = "RECHAZADO";
        private const string PagoReversado = "REVERSADO";
        private const string ComprobanteEmitido = "EMITIDO";
        private const string ComprobanteAnulado = "ANULADO";
        public const string TipoConfirmacion = "CONFIRMACION";
        public const string TipoFactura = "FACTURA";
        private const string MonedaCompra = "USD";

        // Regla del pago simulado (igual que los datos de demostración del script):
        // una tarjeta terminada en 0000 es rechazada; cualquier otra es aprobada.
        private const string TerminacionRechazo = "0000";

        // Serializa los pagos dentro de esta instancia (mismo criterio que Reservas).
        // Además, la compra solo pasa a PAGADA si sigue PENDIENTE (actualización atómica).
        private static readonly SemaphoreSlim PagoGate = new(1, 1);

        private readonly MongoDbContext _context;

        public ComprasController(MongoDbContext context)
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

        // Un pasajero solo accede a sus propias reservas; el personal, a todas.
        private bool PuedeAccederReserva(Reserva reserva) =>
            PuedeGestionar() ||
            (User.IsInRole("Pasajero") && reserva.UsuarioId == UsuarioActual());

        // =====================================================
        // CONSULTAS AUXILIARES
        // =====================================================

        private async Task<Reserva?> ObtenerReservaAsync(ObjectId reservaId) =>
            await _context.Reservas
                .Find(r => r.Id == reservaId)
                .FirstOrDefaultAsync();

        private async Task<List<Asignacion>> AsignacionesPendientesAsync(ObjectId reservaId) =>
            await _context.Asignaciones
                .Find(a => a.ReservaId == reservaId && a.Estado == EstadoPendiente)
                .SortBy(a => a.NumeroAsiento)
                .ToListAsync();

        private async Task<Compra?> CompraConEstadoAsync(ObjectId reservaId, string estado) =>
            await _context.Compras
                .Find(c => c.ReservaId == reservaId && c.Estado == estado)
                .FirstOrDefaultAsync();

        private async Task<int> SiguienteIdCompraAsync()
        {
            int ultimo = await _context.Compras
                .Find(Builders<Compra>.Filter.Empty)
                .SortByDescending(c => c.IdSql)
                .Project(c => c.IdSql)
                .FirstOrDefaultAsync();

            return ultimo + 1;
        }

        // Pagos y comprobantes están embebidos: sus IdSql y números
        // se calculan sobre todas las compras.
        private static int SiguienteIdPago(IEnumerable<Compra> compras) =>
            ReglasCompras.SiguienteIdPago(compras);

        private static int SiguienteIdComprobante(IEnumerable<Compra> compras) =>
            ReglasCompras.SiguienteIdComprobante(compras);

        // Numeración consecutiva con el formato de los datos iniciales: CNF-000010, ACAD-000010.
        private static int SiguienteNumero(IEnumerable<Compra> compras, string prefijo)
        {
            return ReglasCompras.SiguienteNumero(compras, prefijo);
        }

        // Mismo criterio que Reservas: una reserva pendiente vencida pasa a EXPIRADA,
        // sus asignaciones a LIBERADA y su compra pendiente a ANULADA.
        private async Task<bool> ProcesarExpiracionAsync(Reserva reserva)
        {
            if (reserva.Estado != EstadoPendiente
                || !reserva.FechaExpiracion.HasValue
                || reserva.FechaExpiracion.Value > DateTime.UtcNow)
            {
                return false;
            }

            await _context.Asignaciones.UpdateManyAsync(
                a => a.ReservaId == reserva.Id && a.Estado == EstadoPendiente,
                Builders<Asignacion>.Update.Set(a => a.Estado, AsignacionLiberada));

            await _context.Reservas.UpdateOneAsync(
                r => r.Id == reserva.Id && r.Estado == EstadoPendiente,
                Builders<Reserva>.Update.Set(r => r.Estado, ReservaExpirada));

            await _context.Compras.UpdateManyAsync(
                c => c.ReservaId == reserva.Id && c.Estado == EstadoPendiente,
                Builders<Compra>.Update.Set(c => c.Estado, EstadoAnulada));

            reserva.Estado = ReservaExpirada;
            return true;
        }

        // Devuelve una redirección si la reserva no puede pagarse; null si puede.
        private async Task<IActionResult?> VerificarReservaPagableAsync(Reserva reserva)
        {
            string reservaId = reserva.Id.ToString();

            // No se puede pagar dos veces la misma reserva.
            var pagada = await CompraConEstadoAsync(reserva.Id, EstadoPagada);
            if (pagada != null)
            {
                TempData["Mensaje"] = "Esta reserva ya fue pagada.";
                return RedirectToAction(nameof(Confirmacion), new { id = pagada.Id.ToString() });
            }

            if (await ProcesarExpiracionAsync(reserva))
            {
                TempData["Error"] = "La reserva expiró y sus asientos fueron liberados. Crea una nueva reserva.";
                return RedirectToAction("Details", "Reservas", new { id = reservaId });
            }

            if (reserva.Estado != EstadoPendiente)
            {
                TempData["Error"] = $"La reserva está {reserva.Estado} y no puede pagarse.";
                return RedirectToAction("Details", "Reservas", new { id = reservaId });
            }

            return null;
        }

        // Pasajeros, vuelos y aeronaves de las asignaciones, para mostrar nombres y asientos.
        private async Task CargarDetalleAsync(IEnumerable<Asignacion> asignaciones)
        {
            var lista = asignaciones.ToList();
            var pasajeroIds = lista.Select(a => a.PasajeroId).Distinct().ToList();
            var vueloIds = lista.Select(a => a.VueloId).Distinct().ToList();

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

            ViewBag.Asignaciones = lista;
            ViewBag.PasajerosRef = pasajeros.ToDictionary(p => p.Id.ToString());
            ViewBag.VuelosRef = vuelos.ToDictionary(v => v.Id.ToString());
            ViewBag.AeronavesRef = aeronaves.ToDictionary(a => a.Id.ToString());
        }

        private async Task PrepararPagoAsync(
            Reserva reserva,
            List<Asignacion> asignaciones,
            string? claveIdempotencia)
        {
            var compraPendiente = await CompraConEstadoAsync(reserva.Id, EstadoPendiente);

            await CargarDetalleAsync(asignaciones);

            ViewBag.Reserva = reserva;
            ViewBag.CompraPendiente = compraPendiente;
            var importes = ReglasCompras.CalcularImportes(asignaciones);
            ViewBag.Subtotal = importes.Subtotal;
            ViewBag.Descuento = importes.Descuento;
            ViewBag.Cargo = importes.Cargo;
            ViewBag.Total = importes.Total;
            ViewBag.ClaveIdempotencia = compraPendiente?.ClaveIdempotencia
                ?? claveIdempotencia
                ?? Guid.NewGuid().ToString();

            ViewBag.MetodosPago = await _context.Catalogos
                .Find(c => c.Tipo == "MetodoPago" && c.Activo != false)
                .SortBy(c => c.Descripcion)
                .ToListAsync();

            ViewBag.MarcasTarjeta = await _context.Catalogos
                .Find(c => c.Tipo == "MarcaTarjeta" && c.Activa != false)
                .SortBy(c => c.Descripcion)
                .ToListAsync();
        }

        private async Task<IActionResult> RedirigirSegunEstadoAsync(ObjectId compraId)
        {
            var compra = await _context.Compras
                .Find(c => c.Id == compraId)
                .FirstOrDefaultAsync();

            if (compra?.Estado == EstadoPagada)
            {
                TempData["Mensaje"] = "Esta reserva ya fue pagada.";
                return RedirectToAction(nameof(Confirmacion), new { id = compraId.ToString() });
            }

            TempData["Error"] = "La compra cambió de estado mientras se procesaba el pago. Revisa su detalle.";
            return RedirectToAction(nameof(Details), new { id = compraId.ToString() });
        }

        // Compensación: si la reserva no pudo confirmarse, el pago aprobado se reversa,
        // los comprobantes se anulan y la compra vuelve a PENDIENTE.
        private async Task RevertirPagoAsync(
            ObjectId compraId,
            int pagoIdSql,
            List<int> comprobantesIdSql,
            List<ObjectId> asignacionIds)
        {
            try
            {
                var compra = await _context.Compras
                    .Find(c => c.Id == compraId)
                    .FirstOrDefaultAsync();

                if (compra != null)
                {
                    foreach (var pago in compra.Pagos.Where(p => p.IdSql == pagoIdSql))
                    {
                        pago.Estado = PagoReversado;
                        pago.MensajeResultado =
                            "Pago simulado reversado porque no se pudo confirmar la reserva (dato de demostración).";
                    }

                    foreach (var comprobante in compra.Comprobantes
                        .Where(c => comprobantesIdSql.Contains(c.IdSql)))
                    {
                        comprobante.Estado = ComprobanteAnulado;
                    }

                    compra.Estado = EstadoPendiente;

                    await _context.Compras.ReplaceOneAsync(c => c.Id == compraId, compra);
                }

                await _context.Asignaciones.UpdateManyAsync(
                    Builders<Asignacion>.Filter.And(
                        Builders<Asignacion>.Filter.In(a => a.Id, asignacionIds),
                        Builders<Asignacion>.Filter.Eq(a => a.Estado, EstadoConfirmada)),
                    Builders<Asignacion>.Update.Set(a => a.Estado, EstadoPendiente));
            }
            catch (MongoException)
            {
                // Compensación de mejor esfuerzo; se conserva el mensaje original al usuario.
            }
        }

        // Valida los datos del pago simulado contra los catálogos existentes.
        private async Task<(Catalogo? metodo, Catalogo? marca, string numero, string titular)>
            ValidarDatosPagoAsync(PagoCompra pago, string? numeroTarjeta)
        {
            // Los demás campos del subdocumento se generan en el servidor.
            ModelState.Clear();

            var metodo = await _context.Catalogos
                .Find(c => c.Tipo == "MetodoPago" && c.Codigo == pago.MetodoPago && c.Activo != false)
                .FirstOrDefaultAsync();

            if (metodo == null)
            {
                ModelState.AddModelError(
                    nameof(PagoCompra.MetodoPago),
                    "Selecciona un método de pago.");
            }

            var marca = await _context.Catalogos
                .Find(c => c.Tipo == "MarcaTarjeta" && c.Codigo == pago.MarcaTarjeta && c.Activa != false)
                .FirstOrDefaultAsync();

            if (marca == null)
            {
                ModelState.AddModelError(
                    nameof(PagoCompra.MarcaTarjeta),
                    "Selecciona la marca de la tarjeta.");
            }

            string numero = Regex.Replace(numeroTarjeta ?? string.Empty, @"[\s-]", string.Empty);

            if (!Regex.IsMatch(numero, @"^\d+$"))
            {
                ModelState.AddModelError(
                    "numeroTarjeta",
                    "Ingresa el número de la tarjeta de prueba, solo con dígitos.");
            }
            else if (marca?.LongitudNumero is double longitud && longitud > 0)
            {
                if (numero.Length != (int)longitud)
                {
                    ModelState.AddModelError(
                        "numeroTarjeta",
                        $"La tarjeta {marca.Descripcion} debe tener {(int)longitud} dígitos.");
                }
            }
            else if (numero.Length < 12 || numero.Length > 19)
            {
                ModelState.AddModelError(
                    "numeroTarjeta",
                    "El número de tarjeta debe tener entre 12 y 19 dígitos.");
            }

            string titular = (pago.NombreTitular ?? string.Empty).Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(titular))
            {
                ModelState.AddModelError(
                    nameof(PagoCompra.NombreTitular),
                    "Ingresa el nombre del titular.");
            }
            else if (titular.Length > 100
                || !Regex.IsMatch(titular, @"^[A-ZÁÉÍÓÚÑÜ' .-]+$"))
            {
                ModelState.AddModelError(
                    nameof(PagoCompra.NombreTitular),
                    "El nombre del titular solo puede contener letras y espacios.");
            }

            return (metodo, marca, numero, titular);
        }

        // =====================================================
        // MIS COMPRAS Y COMPROBANTES (pantalla 16)
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            List<Compra> datos;

            if (PuedeGestionar())
            {
                datos = await _context.Compras
                    .Find(Builders<Compra>.Filter.Empty)
                    .SortByDescending(c => c.FechaCompra)
                    .ToListAsync();
            }
            else if (User.IsInRole("Pasajero"))
            {
                string usuarioId = UsuarioActual();

                var reservasPropias = await _context.Reservas
                    .Find(r => r.UsuarioId == usuarioId)
                    .Project(r => r.Id)
                    .ToListAsync();

                datos = reservasPropias.Count == 0
                    ? new List<Compra>()
                    : await _context.Compras
                        .Find(Builders<Compra>.Filter.In(c => c.ReservaId, reservasPropias))
                        .SortByDescending(c => c.FechaCompra)
                        .ToListAsync();
            }
            else
            {
                return Forbid();
            }

            var reservaIds = datos.Select(c => c.ReservaId).Distinct().ToList();

            var reservas = reservaIds.Count == 0
                ? new List<Reserva>()
                : await _context.Reservas
                    .Find(Builders<Reserva>.Filter.In(r => r.Id, reservaIds))
                    .ToListAsync();

            var reservasRef = reservas.ToDictionary(r => r.Id.ToString());

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(c =>
                    c.Estado.Contains(buscar, StringComparison.OrdinalIgnoreCase)
                    || (reservasRef.TryGetValue(c.ReservaId.ToString(), out var r)
                        && (r.CodigoReserva ?? "").Contains(buscar, StringComparison.OrdinalIgnoreCase))
                    || (c.Comprobantes ?? new List<ComprobanteCompra>())
                        .Any(x => x.Numero.Contains(buscar, StringComparison.OrdinalIgnoreCase))
                ).ToList();
            }

            ViewBag.ReservasRef = reservasRef;
            ViewBag.Buscar = buscar;
            return View(datos);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var compra = await _context.Compras
                .Find(c => c.Id == oid)
                .FirstOrDefaultAsync();

            if (compra == null)
                return NotFound();

            var reserva = await ObtenerReservaAsync(compra.ReservaId);

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            var asignaciones = await _context.Asignaciones
                .Find(a => a.ReservaId == reserva.Id)
                .SortBy(a => a.NumeroAsiento)
                .ToListAsync();

            await CargarDetalleAsync(asignaciones);
            ViewBag.Reserva = reserva;

            return View(compra);
        }

        // =====================================================
        // PROCESO DE COMPRA Y PAGO (pantalla 11)
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Pagar(string reservaId)
        {
            if (!ObjectId.TryParse(reservaId, out var rid))
                return NotFound();

            var reserva = await ObtenerReservaAsync(rid);

            if (reserva == null)
                return NotFound();

            if (!PuedeAccederReserva(reserva))
                return Forbid();

            var redireccion = await VerificarReservaPagableAsync(reserva);
            if (redireccion != null)
                return redireccion;

            var asignaciones = await AsignacionesPendientesAsync(reserva.Id);

            if (asignaciones.Count == 0)
            {
                TempData["Error"] = "La reserva no tiene asientos pendientes de pago.";
                return RedirectToAction("Details", "Reservas", new { id = reservaId });
            }

            await PrepararPagoAsync(reserva, asignaciones, null);

            return View(new PagoCompra { MetodoPago = "TARJETA_CREDITO" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Pagar(
            string reservaId,
            PagoCompra pago,
            string? numeroTarjeta,
            string? claveIdempotencia)
        {
            if (!ObjectId.TryParse(reservaId, out var rid))
                return NotFound();

            await PagoGate.WaitAsync();

            try
            {
                var reserva = await ObtenerReservaAsync(rid);

                if (reserva == null)
                    return NotFound();

                if (!PuedeAccederReserva(reserva))
                    return Forbid();

                var redireccion = await VerificarReservaPagableAsync(reserva);
                if (redireccion != null)
                    return redireccion;

                // El importe nunca se recibe del formulario:
                // se recalcula con las asignaciones pendientes de la reserva.
                var asignaciones = await AsignacionesPendientesAsync(reserva.Id);
                double total = ReglasCompras.CalcularImportes(asignaciones).Total;

                if (asignaciones.Count == 0 || total <= 0)
                {
                    TempData["Error"] = "La reserva no tiene asientos pendientes de pago.";
                    return RedirectToAction("Details", "Reservas", new { id = reservaId });
                }

                var (metodo, marca, numero, titular) =
                    await ValidarDatosPagoAsync(pago, numeroTarjeta);

                if (!ModelState.IsValid || metodo == null || marca == null)
                {
                    await PrepararPagoAsync(reserva, asignaciones, claveIdempotencia);
                    return View(pago);
                }

                // Una sola compra por reserva: se reutiliza la compra pendiente.
                var compra = await CompraConEstadoAsync(reserva.Id, EstadoPendiente);

                if (compra == null)
                {
                    string clave = Guid.TryParse(claveIdempotencia, out var guid)
                        ? guid.ToString()
                        : Guid.NewGuid().ToString();

                    // Idempotencia: una misma clave no genera una segunda compra.
                    var compraPorClave = await _context.Compras
                        .Find(c => c.ClaveIdempotencia == clave)
                        .FirstOrDefaultAsync();

                    if (compraPorClave != null)
                    {
                        if (compraPorClave.Estado == EstadoPagada)
                            return await RedirigirSegunEstadoAsync(compraPorClave.Id);

                        // La compra anterior con esta clave fue anulada: se usa una clave nueva.
                        clave = Guid.NewGuid().ToString();
                    }

                    compra = new Compra
                    {
                        Id = ObjectId.GenerateNewId(),
                        IdSql = await SiguienteIdCompraAsync(),
                        ReservaId = reserva.Id,
                        FechaCompra = DateTime.UtcNow,
                        Importe = total,
                        Moneda = MonedaCompra,
                        Estado = EstadoPendiente,
                        ClaveIdempotencia = clave,
                        Pagos = new List<PagoCompra>(),
                        Comprobantes = new List<ComprobanteCompra>()
                    };

                    await _context.Compras.InsertOneAsync(compra);
                }

                var compraId = compra.Id;
                var todasLasCompras = await _context.Compras
                    .Find(Builders<Compra>.Filter.Empty)
                    .ToListAsync();

                int intento = (compra.Pagos?.Count ?? 0) + 1;
                bool aprobado = !numero.EndsWith(TerminacionRechazo, StringComparison.Ordinal);

                var nuevoPago = new PagoCompra
                {
                    IdSql = SiguienteIdPago(todasLasCompras),
                    FechaPago = DateTime.UtcNow,
                    Importe = total,
                    Estado = aprobado ? PagoAprobado : PagoRechazado,
                    MetodoPago = metodo.Codigo,
                    MarcaTarjeta = marca.Codigo,
                    UltimosCuatroDigitos = numero[^4..],
                    NombreTitular = titular,
                    CodigoOperacion = $"SIM-{reserva.CodigoReserva ?? "R" + reserva.IdSql}-{intento:D2}",
                    EsSimulado = true,
                    MensajeResultado = aprobado
                        ? "Pago simulado aprobado (dato de demostración)."
                        : "Pago simulado rechazado (dato de demostración)."
                };

                // ---------- PAGO RECHAZADO ----------
                // Se registra el intento; la compra y la reserva siguen PENDIENTES.
                if (!aprobado)
                {
                    var rechazo = await _context.Compras.UpdateOneAsync(
                        c => c.Id == compraId && c.Estado == EstadoPendiente,
                        Builders<Compra>.Update
                            .Push(c => c.Pagos, nuevoPago)
                            .Set(c => c.Importe, total));

                    if (rechazo.ModifiedCount == 0)
                        return await RedirigirSegunEstadoAsync(compraId);

                    TempData["Error"] =
                        "El pago simulado fue rechazado. Tu reserva sigue pendiente: puedes intentarlo con otra tarjeta antes de que venza.";
                    return RedirectToAction(nameof(Pagar), new { reservaId });
                }

                // ---------- PAGO APROBADO ----------
                int siguienteComprobante = SiguienteIdComprobante(todasLasCompras);

                var comprobantes = new List<ComprobanteCompra>
                {
                    new ComprobanteCompra
                    {
                        IdSql = siguienteComprobante,
                        Tipo = TipoConfirmacion,
                        Numero = $"CNF-{SiguienteNumero(todasLasCompras, "CNF-"):D6}",
                        FechaEmision = DateTime.UtcNow,
                        Estado = ComprobanteEmitido
                    },
                    new ComprobanteCompra
                    {
                        IdSql = siguienteComprobante + 1,
                        Tipo = TipoFactura,
                        Numero = $"ACAD-{SiguienteNumero(todasLasCompras, "ACAD-"):D6}",
                        FechaEmision = DateTime.UtcNow,
                        Estado = ComprobanteEmitido
                    }
                };

                // 1. Compra: solo pasa a PAGADA si sigue PENDIENTE.
                //    Esta condición impide un segundo cobro aprobado.
                var resultado = await _context.Compras.UpdateOneAsync(
                    c => c.Id == compraId && c.Estado == EstadoPendiente,
                    Builders<Compra>.Update
                        .Push(c => c.Pagos, nuevoPago)
                        .PushEach(c => c.Comprobantes, comprobantes)
                        .Set(c => c.Estado, EstadoPagada)
                        .Set(c => c.Importe, total));

                if (resultado.ModifiedCount == 0)
                    return await RedirigirSegunEstadoAsync(compraId);

                var asignacionIds = asignaciones.Select(a => a.Id).ToList();

                try
                {
                    // 2. Asignaciones existentes de la reserva: PENDIENTE → CONFIRMADA.
                    //    No se crean asignaciones nuevas.
                    await _context.Asignaciones.UpdateManyAsync(
                        Builders<Asignacion>.Filter.And(
                            Builders<Asignacion>.Filter.In(a => a.Id, asignacionIds),
                            Builders<Asignacion>.Filter.Eq(a => a.Estado, EstadoPendiente)),
                        Builders<Asignacion>.Update.Set(a => a.Estado, EstadoConfirmada));

                    // 3. Reserva: PENDIENTE → CONFIRMADA (ya no expira).
                    var reservaActualizada = await _context.Reservas.UpdateOneAsync(
                        r => r.Id == reserva.Id && r.Estado == EstadoPendiente,
                        Builders<Reserva>.Update
                            .Set(r => r.Estado, EstadoConfirmada)
                            .Set(r => r.FechaExpiracion, (DateTime?)null));

                    if (reservaActualizada.ModifiedCount == 0)
                        throw new InvalidOperationException("La reserva cambió de estado durante el pago.");
                }
                catch (Exception ex) when (ex is MongoException || ex is InvalidOperationException)
                {
                    await RevertirPagoAsync(
                        compraId,
                        nuevoPago.IdSql,
                        comprobantes.Select(c => c.IdSql).ToList(),
                        asignacionIds);

                    TempData["Error"] =
                        "No se pudo confirmar la reserva. El pago simulado fue reversado y no se realizó ningún cargo.";
                    return RedirectToAction("Details", "Reservas", new { id = reservaId });
                }

                TempData["Mensaje"] = "Pago simulado aprobado. Tu reserva quedó confirmada.";
                return RedirectToAction(nameof(Confirmacion), new { id = compraId.ToString() });
            }
            catch (MongoException)
            {
                TempData["Error"] =
                    "No se pudo procesar el pago. La reserva no fue confirmada; inténtalo nuevamente.";
                return RedirectToAction(nameof(Pagar), new { reservaId });
            }
            finally
            {
                PagoGate.Release();
            }
        }

        // =====================================================
        // CONFIRMACIÓN DE COMPRA (pantalla 12)
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Confirmacion(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var compra = await _context.Compras
                .Find(c => c.Id == oid)
                .FirstOrDefaultAsync();

            if (compra == null)
                return NotFound();

            var reserva = await ObtenerReservaAsync(compra.ReservaId);

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            var asignaciones = await _context.Asignaciones
                .Find(a => a.ReservaId == reserva.Id && a.Estado == EstadoConfirmada)
                .SortBy(a => a.NumeroAsiento)
                .ToListAsync();

            await CargarDetalleAsync(asignaciones);
            ViewBag.Reserva = reserva;

            return View(compra);
        }

        // =====================================================
        // VISUALIZACIÓN DE COMPROBANTES (pantalla 16)
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Comprobante(string id, string? tipo)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var compra = await _context.Compras
                .Find(c => c.Id == oid)
                .FirstOrDefaultAsync();

            if (compra == null)
                return NotFound();

            var reserva = await ObtenerReservaAsync(compra.ReservaId);

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            string tipoBuscado = string.IsNullOrWhiteSpace(tipo)
                ? TipoConfirmacion
                : tipo.Trim().ToUpperInvariant();

            var comprobante = (compra.Comprobantes ?? new List<ComprobanteCompra>())
                .Where(c => c.Tipo == tipoBuscado)
                .OrderByDescending(c => c.Estado == ComprobanteEmitido)
                .ThenByDescending(c => c.FechaEmision)
                .FirstOrDefault();

            if (comprobante == null)
            {
                TempData["Error"] = "La compra todavía no tiene ese comprobante.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var asignaciones = await _context.Asignaciones
                .Find(a => a.ReservaId == reserva.Id
                    && (a.Estado == EstadoConfirmada || a.Estado == EstadoPendiente))
                .SortBy(a => a.NumeroAsiento)
                .ToListAsync();

            await CargarDetalleAsync(asignaciones);

            ViewBag.Reserva = reserva;
            ViewBag.Comprobante = comprobante;
            ViewBag.PagoAprobado = (compra.Pagos ?? new List<PagoCompra>())
                .Where(p => p.Estado == PagoAprobado)
                .OrderByDescending(p => p.FechaPago)
                .FirstOrDefault();
            ViewBag.Emisor = await _context.DatosEmisor
                .Find(Builders<DatosEmisor>.Filter.Empty)
                .FirstOrDefaultAsync();

            return View(compra);
        }

        // =====================================================
        // ANULAR COMPRA PENDIENTE (sin pago aprobado)
        // =====================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Anular(string id)
        {
            if (!ObjectId.TryParse(id, out var oid))
                return NotFound();

            var compra = await _context.Compras
                .Find(c => c.Id == oid)
                .FirstOrDefaultAsync();

            if (compra == null)
                return NotFound();

            var reserva = await ObtenerReservaAsync(compra.ReservaId);

            if (reserva == null || !PuedeAccederReserva(reserva))
                return Forbid();

            if (compra.Estado != EstadoPendiente
                || (compra.Pagos ?? new List<PagoCompra>()).Any(p => p.Estado == PagoAprobado))
            {
                TempData["Error"] = "Solo se pueden anular compras pendientes sin pago aprobado.";
                return RedirectToAction(nameof(Details), new { id });
            }

            try
            {
                var resultado = await _context.Compras.UpdateOneAsync(
                    c => c.Id == oid && c.Estado == EstadoPendiente,
                    Builders<Compra>.Update.Set(c => c.Estado, EstadoAnulada));

                TempData[resultado.ModifiedCount == 0 ? "Error" : "Mensaje"] =
                    resultado.ModifiedCount == 0
                        ? "La compra cambió de estado y no pudo anularse."
                        : "Compra anulada. La reserva sigue pendiente hasta que se pague, cancele o venza.";
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se pudo anular la compra. Inténtalo nuevamente.";
            }

            return RedirectToAction(nameof(Details), new { id });
        }

        // Etiqueta amigable para el tipo de comprobante.
        // DP-08: cancelación de compra PAGADA solo por Administrador.
        // No ejecuta reembolso bancario: registra el resultado simulado en pagos embebidos.
        [Authorize(Roles = "Administrador")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelarPagada(string id)
        {
            if (!ObjectId.TryParse(id, out var compraId))
                return NotFound();

            await PagoGate.WaitAsync();
            try
            {
                var compra = await _context.Compras.Find(c => c.Id == compraId)
                    .FirstOrDefaultAsync();
                if (compra == null) return NotFound();
                if (compra.Estado != EstadoPagada)
                {
                    TempData["Error"] = "Solo se puede cancelar una compra pagada.";
                    return RedirectToAction(nameof(Details), new { id });
                }
                var reserva = await ObtenerReservaAsync(compra.ReservaId);
                if (reserva == null) return NotFound();
                var asignaciones = await _context.Asignaciones
                    .Find(a => a.ReservaId == reserva.Id).ToListAsync();
                if (asignaciones.Count == 0 || asignaciones.Any(a =>
                    a.CheckIn != null && a.CheckIn.Estado == "COMPLETADO"))
                {
                    TempData["Error"] = "No se cancela una compra con check-in completado.";
                    return RedirectToAction(nameof(Details), new { id });
                }
                var idsVuelos = asignaciones.Select(a => a.VueloId).Distinct().ToList();
                var vuelos = await _context.Vuelos
                    .Find(Builders<Vuelo>.Filter.In(v => v.Id, idsVuelos)).ToListAsync();
                var salidas = vuelos.Select(ReglasReservas.ObtenerSalidaLocal).ToList();
                var ahora = ReglasReservas.AhoraEcuador();
                if (vuelos.Count != idsVuelos.Count || salidas.Any(s => !s.HasValue || s.Value <= ahora))
                {
                    TempData["Error"] = "El vuelo ya salió o no es posible validar su horario.";
                    return RedirectToAction(nameof(Details), new { id });
                }
                var reintegro = ReglasCompras.ReintegroSimulado(
                    compra.Importe, salidas.Min(s => s!.Value), ahora);

                // Se cambia primero la compra con condición de estado, para evitar doble cancelación.
                var cambio = await _context.Compras.UpdateOneAsync(
                    c => c.Id == compraId && c.Estado == EstadoPagada,
                    Builders<Compra>.Update.Set(c => c.Estado, EstadoAnulada));
                if (cambio.ModifiedCount != 1)
                {
                    TempData["Error"] = "La compra ya cambió de estado.";
                    return RedirectToAction(nameof(Details), new { id });
                }
                // Conserva el historial original; el estado del pago registra la simulación.
                foreach (var pago in compra.Pagos.Where(x => x.Estado == PagoAprobado))
                {
                    pago.Estado = "REEMBOLSO_SIMULADO";
                    pago.MensajeResultado = $"Reintegro académico simulado: USD {reintegro:N2}; sin transferencia real.";
                }
                foreach (var comprobante in compra.Comprobantes.Where(x => x.Estado == ComprobanteEmitido))
                    comprobante.Estado = ComprobanteAnulado;
                compra.Estado = EstadoAnulada;
                await _context.Compras.ReplaceOneAsync(c => c.Id == compraId, compra);
                await _context.Reservas.UpdateOneAsync(
                    r => r.Id == reserva.Id && r.Estado == EstadoConfirmada,
                    Builders<Reserva>.Update.Set(r => r.Estado, "CANCELADA"));
                await _context.Asignaciones.UpdateManyAsync(
                    a => a.ReservaId == reserva.Id && a.Estado == EstadoConfirmada,
                    Builders<Asignacion>.Update.Set(a => a.Estado, "CANCELADA"));

                TempData["Mensaje"] = $"Compra cancelada. Reintegro SIMULADO: USD {reintegro:N2}. No se realizó transferencia bancaria.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (MongoException)
            {
                TempData["Error"] = "No se completó la cancelación. Verifica los estados en MongoDB antes de reintentar.";
                return RedirectToAction(nameof(Details), new { id });
            }
            finally { PagoGate.Release(); }
        }

        public static string NombreTipoComprobante(string? tipo) => tipo switch
        {
            TipoConfirmacion => "Confirmación de la operación",
            TipoFactura => "Comprobante de venta académico",
            "NOTA_CREDITO" => "Nota de crédito académica",
            _ => tipo ?? "Comprobante"
        };
    }
}
