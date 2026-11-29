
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
    public class ReservasController : Controller
    {
        private readonly MongoDbContext _context;

        public ReservasController(MongoDbContext context)
        {
            _context = context;
        }

        // =====================================================
        // IDENTIFICAR PERMISOS
        // =====================================================

        private bool PuedeConsultarTodas()
        {
            return User.IsInRole("Superusuario")
                || User.IsInRole("Administrador")
                || User.IsInRole("Counter");
        }

        private string ObtenerUsuarioId()
        {
            return User.FindFirstValue(
                ClaimTypes.NameIdentifier) ?? string.Empty;
        }

        // =====================================================
        // CONSULTA SEGÚN EL USUARIO
        // =====================================================

        private FilterDefinition<Reserva> ConstruirFiltroUsuario()
        {
            var filtro = Builders<Reserva>.Filter.Empty;

            if (!PuedeConsultarTodas())
            {
                string usuarioId = ObtenerUsuarioId();

                filtro = Builders<Reserva>.Filter.Eq(
                    x => x.UsuarioId,
                    usuarioId);
            }

            return filtro;
        }

        // =====================================================
        // LISTAR Y BUSCAR RESERVAS
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            if (!PuedeConsultarTodas() &&
                !User.IsInRole("Pasajero"))
            {
                return Forbid();
            }

            var filtro = ConstruirFiltroUsuario();

            var datos = await _context.Reservas
                .Find(filtro)
                .SortByDescending(x => x.FechaCreacion)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();

                datos = datos.Where(x =>
                    (x.CodigoReserva ?? "").Contains(
                        buscar,
                        StringComparison.OrdinalIgnoreCase)

                    || x.Estado.Contains(
                        buscar,
                        StringComparison.OrdinalIgnoreCase)

                    || x.IdSql.ToString().Contains(buscar)
                ).ToList();
            }

            ViewBag.Buscar = buscar;

            return View(datos);
        }

        // =====================================================
        // MIS RESERVAS
        // =====================================================

        [Authorize(Roles = "Pasajero")]
        [HttpGet]
        public IActionResult MisReservas()
        {
            return RedirectToAction(nameof(Index));
        }

        // =====================================================
        // DETALLES DE UNA RESERVA
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!PuedeConsultarTodas() &&
                !User.IsInRole("Pasajero"))
            {
                return Forbid();
            }

            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var filtroId = Builders<Reserva>.Filter.Eq(
                x => x.Id,
                objectId);

            var filtroUsuario = ConstruirFiltroUsuario();

            var filtroFinal = Builders<Reserva>.Filter.And(
                filtroId,
                filtroUsuario);

            var dato = await _context.Reservas
                .Find(filtroFinal)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            return View(dato);
        }
    }
}
