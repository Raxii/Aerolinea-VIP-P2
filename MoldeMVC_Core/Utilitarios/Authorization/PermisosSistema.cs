using System.Security.Claims;
using Microsoft.AspNetCore.Identity;

namespace MoldeMVC_Core.Utilitarios.Authorization
{
    // Catálogo de módulos y acciones cuyos permisos se guardan como claims
    // en AspNetRoleClaims (tipo "Permission", valor "Modulo.Accion").
    // Es un catálogo de constantes, igual que PoliticasAutorizacion; no es un ViewModel.
    public static class PermisosSistema
    {
        public const string TipoClaim = "Permission";

        // Acciones estándar del CRUD
        public const string Ver = "Ver";
        public const string Crear = "Crear";
        public const string Actualizar = "Actualizar";
        public const string Eliminar = "Eliminar";

        public static readonly string[] Acciones = { Ver, Crear, Actualizar, Eliminar };

        // Módulos del sistema: código del permiso, nombre visible, controlador, descripción e ícono.
        public static readonly (string Codigo, string Nombre, string Controlador, string Descripcion, string Icono)[] Modulos =
        {
            ("Vuelos", "Vuelos", "Vuelos", "Programación de vuelos y aeronave asignada.", "🛫"),
            ("Itinerarios", "Itinerarios", "Itinerarios", "Recorridos con uno o varios tramos.", "🗺️"),
            ("Rutas", "Rutas", "Rutas", "Origen, destino, tarifas y frecuencias.", "🧭"),
            ("Aeropuertos", "Aeropuertos", "Aeropuertos", "Aeropuertos que operan las rutas.", "🏢"),
            ("Aeronaves", "Aeronaves", "Aeronaves", "Flota, modelo y distribución de asientos.", "✈️"),
            ("Pasajeros", "Pasajeros", "Pasajeros", "Datos de las personas que viajan.", "🧑"),
            ("Reservas", "Reservas", "Reservas", "Reservas de asientos y su estado.", "📋"),
            ("Asignaciones", "Asignaciones", "Asignaciones", "Asientos asignados a cada pasajero.", "💺"),
            ("Compras", "Compras y comprobantes", "Compras", "Pagos simulados y comprobantes emitidos.", "💳"),
            ("CheckIn", "Check-in", "CheckIn", "Check-in en línea de los pasajeros.", "✅"),
            ("Catalogos", "Catálogos", "Catalogos", "Estados, tipos y catálogos del sistema.", "📚"),
            ("DatosEmisor", "Datos del emisor", "DatosEmisor", "Datos que aparecen en los comprobantes.", "🏷️")
        };

        public static string Valor(string modulo, string accion) => $"{modulo}.{accion}";

        // Solo se aceptan combinaciones existentes en el catálogo.
        public static bool EsPermisoValido(string? valor) =>
            !string.IsNullOrWhiteSpace(valor) &&
            Modulos.Any(m => Acciones.Any(a => Valor(m.Codigo, a) == valor));

        // Permisos iniciales de cada rol (se crean solo si el rol aún no tiene permisos).
        // El Superusuario no necesita claims: siempre tiene acceso total.
        private static IEnumerable<string> PermisosIniciales(string rol)
        {
            string[] Todo(string modulo) => Acciones.Select(a => Valor(modulo, a)).ToArray();

            return rol switch
            {
                PoliticasAutorizacion.RolAdministrador =>
                    Modulos.SelectMany(m => Todo(m.Codigo)),

                PoliticasAutorizacion.RolCounter => new[]
                {
                    Valor("Vuelos", Ver), Valor("Itinerarios", Ver),
                    Valor("Pasajeros", Ver), Valor("Pasajeros", Crear), Valor("Pasajeros", Actualizar),
                    Valor("Reservas", Ver), Valor("Reservas", Crear),
                    Valor("Asignaciones", Ver), Valor("Asignaciones", Crear), Valor("Asignaciones", Actualizar),
                    Valor("Compras", Ver), Valor("Compras", Crear),
                    Valor("CheckIn", Ver), Valor("CheckIn", Crear), Valor("CheckIn", Actualizar)
                },

                PoliticasAutorizacion.RolPasajero => new[]
                {
                    Valor("Vuelos", Ver), Valor("Itinerarios", Ver),
                    Valor("Reservas", Ver), Valor("Reservas", Crear),
                    Valor("Compras", Ver), Valor("Compras", Crear),
                    Valor("CheckIn", Ver), Valor("CheckIn", Crear)
                },

                _ => Array.Empty<string>()
            };
        }

        // Inicialización por código, en el mismo punto que los roles y usuarios iniciales.
        public static async Task CrearPermisosInicialesAsync(IServiceProvider services)
        {
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();

            foreach (var nombreRol in new[]
            {
                PoliticasAutorizacion.RolAdministrador,
                PoliticasAutorizacion.RolCounter,
                PoliticasAutorizacion.RolPasajero
            })
            {
                var rol = await roleManager.FindByNameAsync(nombreRol);
                if (rol == null)
                    continue;

                var claims = await roleManager.GetClaimsAsync(rol);

                // No se sobrescriben permisos que el Superusuario ya configuró.
                if (claims.Any(c => c.Type == TipoClaim))
                    continue;

                foreach (var permiso in PermisosIniciales(nombreRol))
                {
                    var resultado = await roleManager.AddClaimAsync(rol, new Claim(TipoClaim, permiso));

                    if (!resultado.Succeeded)
                    {
                        throw new InvalidOperationException(
                            $"No se pudo crear el permiso {permiso} del rol {nombreRol}.");
                    }
                }
            }
        }

        // Permisos efectivos de un usuario: unión de los permisos de todos sus roles.
        // Se leen desde AspNetRoleClaims en cada consulta, así los cambios se ven sin cerrar sesión.
        public static async Task<HashSet<string>> ObtenerPermisosUsuarioAsync(
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ClaimsPrincipal principal)
        {
            var permisos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var usuario = await userManager.GetUserAsync(principal);
            if (usuario == null)
                return permisos;

            var roles = await userManager.GetRolesAsync(usuario);

            if (roles.Contains(PoliticasAutorizacion.RolSuperusuario))
            {
                foreach (var modulo in Modulos)
                    foreach (var accion in Acciones)
                        permisos.Add(Valor(modulo.Codigo, accion));

                return permisos;
            }

            foreach (var nombreRol in roles)
            {
                var rol = await roleManager.FindByNameAsync(nombreRol);
                if (rol == null)
                    continue;

                foreach (var claim in await roleManager.GetClaimsAsync(rol))
                {
                    if (claim.Type == TipoClaim)
                        permisos.Add(claim.Value);
                }
            }

            return permisos;
        }
    }
}
