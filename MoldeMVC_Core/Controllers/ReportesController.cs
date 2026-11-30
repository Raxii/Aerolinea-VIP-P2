using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize(Roles = "Superusuario,Administrador")]
    public class ReportesController : Controller
    {
        private readonly MongoDbContext _context;

        public ReportesController(MongoDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index(DateTime? desde, DateTime? hasta)
        {
            if (desde.HasValue && hasta.HasValue && desde.Value.Date > hasta.Value.Date)
            {
                ViewBag.Error = "La fecha inicial no puede ser posterior a la fecha final.";
                desde = null;
                hasta = null;
            }

            var reservas = await _context.Reservas
                .Find(Builders<Reserva>.Filter.Empty)
                .ToListAsync();

            var compras = await _context.Compras
                .Find(Builders<Compra>.Filter.Empty)
                .ToListAsync();

            var vuelos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .ToListAsync();

            var asignaciones = await _context.Asignaciones
                .Find(Builders<Asignacion>.Filter.Empty)
                .ToListAsync();

            var reservasPeriodo = reservas
                .Where(x => EnRango(x.FechaCreacion, desde, hasta))
                .ToList();

            var comprasPeriodo = compras
                .Where(x => EnRango(x.FechaCompra, desde, hasta))
                .OrderByDescending(x => x.FechaCompra)
                .ToList();

            var vuelosPeriodo = vuelos
                .Where(x => EnRango(x.FechaOperacion, desde, hasta))
                .ToList();

            var asignacionesPeriodo = asignaciones
                .Where(x => EnRango(x.FechaAsignacion, desde, hasta))
                .ToList();

            var comprasPagadas = comprasPeriodo
                .Where(x => string.Equals(x.Estado, "PAGADA", StringComparison.OrdinalIgnoreCase))
                .ToList();

            ViewBag.Desde = desde;
            ViewBag.Hasta = hasta;
            ViewBag.TotalReservas = reservasPeriodo.Count;
            ViewBag.ReservasPendientes = reservasPeriodo.Count(x => EsEstado(x.Estado, "PENDIENTE"));
            ViewBag.ReservasConfirmadas = reservasPeriodo.Count(x => EsEstado(x.Estado, "CONFIRMADA"));
            ViewBag.ReservasExpiradas = reservasPeriodo.Count(x => EsEstado(x.Estado, "EXPIRADA"));
            ViewBag.TotalVuelos = vuelosPeriodo.Count;
            ViewBag.TotalAsignaciones = asignacionesPeriodo.Count;
            ViewBag.AsignacionesConfirmadas = asignacionesPeriodo.Count(x => EsEstado(x.Estado, "CONFIRMADA"));
            ViewBag.TotalCompras = comprasPeriodo.Count;
            ViewBag.ComprasPagadas = comprasPagadas.Count;
            ViewBag.ComprasPendientes = comprasPeriodo.Count(x => EsEstado(x.Estado, "PENDIENTE"));
            ViewBag.IngresosConfirmados = comprasPagadas.Sum(x => x.Importe);
            ViewBag.ComprasRecientes = comprasPeriodo.Take(10).ToList();
            ViewBag.ReservasPorId = reservas.ToDictionary(x => x.Id.ToString(), x => x);

            return View();
        }

        [HttpGet]
        public async Task<IActionResult> ExportarCsv(DateTime? desde, DateTime? hasta)
        {
            if (desde.HasValue && hasta.HasValue && desde.Value.Date > hasta.Value.Date)
            {
                TempData["Error"] = "No se pudo exportar: la fecha inicial es posterior a la fecha final.";
                return RedirectToAction(nameof(Index));
            }

            var compras = await _context.Compras
                .Find(Builders<Compra>.Filter.Empty)
                .ToListAsync();

            compras = compras
                .Where(x => EnRango(x.FechaCompra, desde, hasta))
                .OrderByDescending(x => x.FechaCompra)
                .ToList();

            var reservaIds = compras.Select(x => x.ReservaId).Distinct().ToList();

            var reservas = reservaIds.Count == 0
                ? new List<Reserva>()
                : await _context.Reservas
                    .Find(Builders<Reserva>.Filter.In(x => x.Id, reservaIds))
                    .ToListAsync();

            var reservasPorId = reservas.ToDictionary(x => x.Id.ToString(), x => x);

            var csv = new StringBuilder();
            csv.AppendLine("Fecha compra,Codigo reserva,Estado,Importe,Moneda,Comprobantes");

            foreach (var compra in compras)
            {
                reservasPorId.TryGetValue(compra.ReservaId.ToString(), out var reserva);
                string comprobantes = string.Join(" | ",
                    (compra.Comprobantes ?? new List<ComprobanteCompra>())
                    .Select(x => x.Numero));

                csv.Append(CampoCsv(compra.FechaCompra.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',');
                csv.Append(CampoCsv(reserva?.CodigoReserva ?? string.Empty)).Append(',');
                csv.Append(CampoCsv(compra.Estado)).Append(',');
                csv.Append(compra.Importe.ToString("0.00", CultureInfo.InvariantCulture)).Append(',');
                csv.Append(CampoCsv(compra.Moneda)).Append(',');
                csv.Append(CampoCsv(comprobantes)).AppendLine();
            }

            byte[] contenido = Encoding.UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(csv.ToString()))
                .ToArray();

            string nombre = $"reporte-compras-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
            return File(contenido, "text/csv; charset=utf-8", nombre);
        }

        private static bool EnRango(DateTime fecha, DateTime? desde, DateTime? hasta)
        {
            if (desde.HasValue && fecha.Date < desde.Value.Date)
                return false;

            if (hasta.HasValue && fecha.Date > hasta.Value.Date)
                return false;

            return true;
        }

        private static bool EsEstado(string? actual, string esperado) =>
            string.Equals(actual, esperado, StringComparison.OrdinalIgnoreCase);

        private static string CampoCsv(string? valor) =>
            "\"" + (valor ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
