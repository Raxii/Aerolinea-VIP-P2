using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MoldeMVC_Core.Utilitarios.Authorization;

namespace MoldeMVC_Core.Controllers
{
    // Gestión de permisos por rol (dashboard de permisos).
    // Los permisos se guardan como claims en AspNetRoleClaims:
    // tipo "Permission", valor "Modulo.Accion" (por ejemplo "Pasajeros.Ver").
    // Sin ViewModels: la vista recibe el IdentityRole y los permisos por ViewBag.
    [Authorize(Roles = PoliticasAutorizacion.RolSuperusuario)]
    public class PermisosController : Controller
    {
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly UserManager<IdentityUser> _userManager;

        public PermisosController(
            RoleManager<IdentityRole> roleManager,
            UserManager<IdentityUser> userManager)
        {
            _roleManager = roleManager;
            _userManager = userManager;
        }

        // Lista de roles para elegir cuál configurar.
        [HttpGet]
        public async Task<IActionResult> Listar()
        {
            var roles = await _roleManager.Roles
                .OrderBy(r => r.Name)
                .ToListAsync();

            // Cantidad de permisos y usuarios por rol, para mostrar en la tabla.
            var cantidadPermisos = new Dictionary<string, int>();
            var cantidadUsuarios = new Dictionary<string, int>();

            foreach (var rol in roles)
            {
                var claims = await _roleManager.GetClaimsAsync(rol);
                cantidadPermisos[rol.Id] = claims.Count(c => c.Type == PermisosSistema.TipoClaim);
                cantidadUsuarios[rol.Id] = (await _userManager.GetUsersInRoleAsync(rol.Name!)).Count;
            }

            ViewBag.CantidadPermisos = cantidadPermisos;
            ViewBag.CantidadUsuarios = cantidadUsuarios;
            ViewBag.TotalPermisos = PermisosSistema.Modulos.Length * PermisosSistema.Acciones.Length;

            return View(roles);
        }

        // Matriz de permisos ON/OFF del rol, leída desde AspNetRoleClaims.
        [HttpGet]
        public async Task<IActionResult> Index(string rolId)
        {
            if (string.IsNullOrWhiteSpace(rolId))
                return RedirectToAction(nameof(Listar));

            var rol = await _roleManager.FindByIdAsync(rolId);
            if (rol == null)
                return NotFound();

            var claims = await _roleManager.GetClaimsAsync(rol);

            ViewBag.PermisosActivos = claims
                .Where(c => c.Type == PermisosSistema.TipoClaim)
                .Select(c => c.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            ViewBag.EsSuperusuario = string.Equals(
                rol.Name, PoliticasAutorizacion.RolSuperusuario, StringComparison.OrdinalIgnoreCase);

            return View(rol);
        }

        // Guarda los permisos activos: elimina los claims anteriores del rol
        // e inserta únicamente los switches que quedaron encendidos.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Guardar(string rolId, List<string>? permisos)
        {
            var rol = await _roleManager.FindByIdAsync(rolId);
            if (rol == null)
                return NotFound();

            // El Superusuario conserva siempre el acceso total.
            if (string.Equals(rol.Name, PoliticasAutorizacion.RolSuperusuario, StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Los permisos del Superusuario no se modifican: siempre tiene acceso total.";
                return RedirectToAction(nameof(Index), new { rolId });
            }

            // Solo se aceptan permisos existentes en el catálogo.
            var seleccionados = (permisos ?? new List<string>())
                .Where(PermisosSistema.EsPermisoValido)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var actuales = (await _roleManager.GetClaimsAsync(rol))
                .Where(c => c.Type == PermisosSistema.TipoClaim)
                .ToList();

            foreach (var claim in actuales)
            {
                var resultado = await _roleManager.RemoveClaimAsync(rol, claim);
                if (!resultado.Succeeded)
                {
                    TempData["Error"] = "No se pudieron actualizar los permisos. Inténtalo nuevamente.";
                    return RedirectToAction(nameof(Index), new { rolId });
                }
            }

            foreach (var permiso in seleccionados)
            {
                var resultado = await _roleManager.AddClaimAsync(
                    rol, new Claim(PermisosSistema.TipoClaim, permiso));

                if (!resultado.Succeeded)
                {
                    TempData["Error"] = "Algunos permisos no se pudieron guardar. Revisa la configuración.";
                    return RedirectToAction(nameof(Index), new { rolId });
                }
            }

            TempData["Mensaje"] = $"Permisos del rol {rol.Name} actualizados ({seleccionados.Count} activos).";
            return RedirectToAction(nameof(Listar));
        }
    }
}
