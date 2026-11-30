using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MoldeMVC_Core.Utilitarios.Authorization;

namespace MoldeMVC_Core.Controllers
{
    // Panel principal (MOD-12, pantalla 17): accesos funcionales a los módulos
    // según los permisos que el rol del usuario tiene en AspNetRoleClaims.
    [Authorize]
    public class DashboardController : Controller
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;

        public DashboardController(
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager)
        {
            _userManager = userManager;
            _roleManager = roleManager;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var permisos = await PermisosSistema.ObtenerPermisosUsuarioAsync(
                _userManager, _roleManager, User);

            var usuario = await _userManager.GetUserAsync(User);

            ViewBag.Permisos = permisos;
            ViewBag.Roles = usuario == null
                ? new List<string>()
                : (await _userManager.GetRolesAsync(usuario)).ToList();

            return View();
        }
    }
}
