using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using AerolineaVIP.Pruebas.Infraestructura;
using MoldeMVC_Core.Models;
using MoldeMVC_Core.Utilitarios.Filters;
using MoldeMVC_Core.Utilitarios.ReglasNegocio;

namespace AerolineaVIP.Pruebas.Integracion
{
    // Casos de prueba CP-001 a CP-032 (enunciado, sección 13.7).
    // Se ejecutan contra la aplicación real en memoria y las bases locales.
    // Los datos creados llevan el prefijo PRUEBA- y se eliminan al finalizar.
    [Collection("Sistema")]
    public class CasosPrueba
    {
        private readonly SistemaFixture _s;
        private const string TarjetaAprobada = "4111111111111111";
        private const string TarjetaRechazada = "4111111111110000";

        public CasosPrueba(SistemaFixture sistema) => _s = sistema;

        // ---------- Auxiliares ----------
        private async Task<ObjectId> NuevoVueloAsync() => (await _s.NuevoVueloAsync()).Id;
        private Pasajero P(int i) => _s.PasajerosPrueba[i];

        private async Task<List<int>> AsientosLibresAsync(ObjectId vueloId)
        {
            var ocupados = (await _s.Mongo.Asignaciones
                    .Find(a => a.VueloId == vueloId && (a.Estado == "PENDIENTE" || a.Estado == "CONFIRMADA"))
                    .ToListAsync())
                .Select(a => a.NumeroAsiento).ToHashSet();
            return _s.AeronavePrueba.Asientos.Select(a => a.NumeroAsiento).Where(n => !ocupados.Contains(n)).ToList();
        }

        private async Task<string> ReservarAsync(HttpClient cliente, int indicePasajero, ObjectId? vueloId = null)
        {
            var vuelo = vueloId ?? await NuevoVueloAsync();
            var libre = (await AsientosLibresAsync(vuelo)).First();
            var r = await Http.CrearReservaAsync(cliente, vuelo, new[] { (P(indicePasajero).Id, libre) });
            return Http.IdDesdeRedireccion(r);
        }

        private async Task<Reserva?> ReservaAsync(string id) =>
            ObjectId.TryParse(id, out var oid) ? await _s.Mongo.Reservas.Find(r => r.Id == oid).FirstOrDefaultAsync() : null;

        private async Task<Compra?> CompraDeAsync(string reservaId)
        {
            var oid = ObjectId.Parse(reservaId);
            return await _s.Mongo.Compras.Find(c => c.ReservaId == oid).SortByDescending(c => c.FechaCompra).FirstOrDefaultAsync();
        }

        // =========================== IDENTIDAD ===========================

        [Fact(DisplayName = "CP-001 Registro válido (Alta)")]
        public async Task CP001_RegistroValido()
        {
            var cliente = Http.Cliente(_s);
            string usuario = "prueba" + Random.Shared.Next(100000, 999999);
            _s.RegistrarUsuarioCreado(usuario);

            await Http.EnviarFormularioAsync(cliente, "/Identity/Account/Register", "/Identity/Account/Register", new()
            {
                new("Input.UserName", usuario),
                new("Input.Email", usuario + "@aerolineavip.test"),
                new("Input.Password", "123"),
                new("Input.ConfirmPassword", "123")
            });

            using var scope = _s.Fabrica.Services.CreateScope();
            var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var creado = await usuarios.FindByNameAsync(usuario);
            Assert.NotNull(creado);
            Assert.True(await usuarios.IsInRoleAsync(creado!, "Pasajero"));
            Assert.False(await usuarios.IsInRoleAsync(creado!, "Administrador"));
        }

        [Fact(DisplayName = "CP-002 Inicio de sesión válido (Crítica)")]
        public async Task CP002_InicioSesionValido()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var r = await cliente.GetAsync("/Reservas");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        [Fact(DisplayName = "CP-003 Credenciales incorrectas (Crítica)")]
        public async Task CP003_CredencialesIncorrectas()
        {
            var cliente = Http.Cliente(_s);
            var login = await Http.IniciarSesionAsync(cliente, "pasajero", "claveIncorrecta");
            var html = await login.Content.ReadAsStringAsync();

            Assert.NotEqual(HttpStatusCode.Redirect, login.StatusCode);
            Assert.DoesNotContain("PasswordHash", html);
            var r = await cliente.GetAsync("/Reservas");
            Assert.Contains("/Identity/Account/Login", r.Headers.Location?.ToString() ?? "");
        }

        [Fact(DisplayName = "CP-004 Acceso administrativo indebido (Crítica)")]
        public async Task CP004_AccesoAdministrativoIndebido()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            foreach (var url in new[] { "/Reportes", "/Aeronaves/Create", "/Permisos/Listar", "/Vuelos/Create" })
            {
                var r = await cliente.GetAsync(url);
                Assert.NotEqual(HttpStatusCode.OK, r.StatusCode);
                Assert.Contains("AccessDenied", r.Headers.Location?.ToString() ?? "");
            }
        }

        // ====================== BÚSQUEDA Y PROGRAMACIÓN ======================

        [Fact(DisplayName = "CP-005 Búsqueda por origen, destino y fecha (Alta)")]
        public async Task CP005_Busqueda()
        {
            var cliente = Http.Cliente(_s);
            var html = await (await cliente.GetAsync("/")).Content.ReadAsStringAsync();
            Assert.Contains(_s.VueloPrueba.Id.ToString(), html);
            Assert.Contains(_s.VueloPrueba.Ruta.Origen.CodigoIATA, html);
        }

        [Fact(DisplayName = "CP-006 Día de operación no válido (Crítica)")]
        public async Task CP006_DiaOperacionNoValido()
        {
            var programados = await _s.Mongo.Vuelos
                .Find(v => v.Estado == "PROGRAMADO" && v.Id != _s.VueloPrueba.Id).ToListAsync();
            var invalidos = programados.Where(v =>
            {
                int dia = v.FechaOperacion.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)v.FechaOperacion.DayOfWeek;
                return v.Frecuencia == null || v.Frecuencia.DiaSemana != dia;
            }).Select(v => v.IdSql).ToList();

            Assert.True(invalidos.Count == 0,
                "Vuelos programados en un día que no corresponde a su frecuencia: " + string.Join(", ", invalidos));
        }

        [Fact(DisplayName = "CP-007 Verificación de horarios (Alta)")]
        public async Task CP007_Horarios()
        {
            var cliente = await Http.ConSesionAsync(_s, "administrador");
            var html = await (await cliente.GetAsync($"/Vuelos/Details/{_s.VueloPrueba.Id}")).Content.ReadAsStringAsync();
            Assert.Contains(_s.VueloPrueba.Frecuencia.HoraSalida, html);
            Assert.Contains(_s.VueloPrueba.Ruta.Origen.CodigoIATA, html);
            Assert.Contains(_s.VueloPrueba.Ruta.Destino.CodigoIATA, html);
        }

        [Fact(DisplayName = "CP-008 Viaje a Galápagos con escala: 4 tramos en orden (Crítica)")]
        public async Task CP008_Galapagos()
        {
            var vuelos = (await _s.Mongo.Vuelos.Find(_ => true).ToListAsync()).ToDictionary(v => v.Id);
            var itinerarios = await _s.Mongo.Itinerarios.Find(_ => true).ToListAsync();
            var galapagos = itinerarios.FirstOrDefault(i => i.Tramos.Any(t =>
                vuelos.TryGetValue(t.VueloId, out var v) &&
                (v.Ruta.Origen.CodigoIATA == "GPS" || v.Ruta.Destino.CodigoIATA == "GPS")));

            Assert.True(galapagos != null, "No existe un itinerario de Galápagos configurado.");
            var tramos = galapagos!.ObtenerTramosOrdenados().Select(t => vuelos[t.VueloId]).ToList();
            Assert.Equal(4, tramos.Count);
            Assert.True(ReglasItinerarios.ValidarGalapagos(tramos, out var motivo), motivo);
        }

        // ========================= FLOTA Y ASIENTOS =========================

        [Fact(DisplayName = "CP-009 Límite de siete asientos: octava ocupación rechazada (Crítica)")]
        public async Task CP009_LimiteSieteAsientos()
        {
            var vueloId = await NuevoVueloAsync();
            var cliente = await Http.ConSesionAsync(_s, "counter");
            long antes = await _s.Mongo.Asignaciones.CountDocumentsAsync(a => a.VueloId == vueloId);
            var items = Enumerable.Range(0, 8).Select(i => (P(i).Id, i + 1)).ToList();
            var r = await Http.CrearReservaAsync(cliente, vueloId, items);
            long despues = await _s.Mongo.Asignaciones.CountDocumentsAsync(a => a.VueloId == vueloId);

            Assert.NotEqual(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Equal(antes, despues);
        }

        [Fact(DisplayName = "CP-010 Asignación de aeronave con conflicto horario (Crítica)")]
        public void CP010_ConflictoHorario()
        {
            var a = _s.VueloPrueba;
            var b = new Vuelo
            {
                FechaOperacion = a.FechaOperacion,
                Ruta = a.Ruta,
                Frecuencia = new FrecuenciaVuelo { HoraSalida = a.Frecuencia.HoraSalida, HoraLlegada = a.Frecuencia.HoraLlegada }
            };
            Assert.True(ReglasVuelos.ConflictoOperacional(b, a, out var motivo));
            Assert.False(string.IsNullOrEmpty(motivo));
        }

        [Fact(DisplayName = "CP-011 Aeronave no disponible no se acepta (Crítica)")]
        public void CP011_AeronaveNoDisponible()
        {
            var aeronave = _s.AeronavePrueba;
            var copia = new Aeronave
            {
                Estado = "MANTENIMIENTO",
                Modelo = aeronave.Modelo,
                Asientos = aeronave.Asientos
            };
            Assert.False(ReglasReservas.AeronaveAdmiteReservas(_s.VueloPrueba, copia));
        }

        [Fact(DisplayName = "CP-012 Asiento ya ocupado: segunda asignación rechazada (Crítica)")]
        public async Task CP012_AsientoOcupado()
        {
            var vueloId = await NuevoVueloAsync();
            var cliente = await Http.ConSesionAsync(_s, "counter");
            int asiento = (await AsientosLibresAsync(vueloId)).First();
            await Http.CrearReservaAsync(cliente, vueloId, new[] { (P(0).Id, asiento) });
            await Http.CrearReservaAsync(cliente, vueloId, new[] { (P(1).Id, asiento) });

            long activos = await _s.Mongo.Asignaciones.CountDocumentsAsync(a =>
                a.VueloId == vueloId && a.NumeroAsiento == asiento && (a.Estado == "PENDIENTE" || a.Estado == "CONFIRMADA"));
            Assert.Equal(1, activos);
        }

        [Fact(DisplayName = "CP-013 Solicitudes concurrentes por el mismo asiento (Crítica)")]
        public async Task CP013_Concurrencia()
        {
            var vueloId = await NuevoVueloAsync();
            var c1 = await Http.ConSesionAsync(_s, "counter");
            var c2 = await Http.ConSesionAsync(_s, "administrador");
            int asiento = (await AsientosLibresAsync(vueloId)).Last();

            await Task.WhenAll(
                Http.CrearReservaAsync(c1, vueloId, new[] { (P(2).Id, asiento) }),
                Http.CrearReservaAsync(c2, vueloId, new[] { (P(3).Id, asiento) }));

            long activos = await _s.Mongo.Asignaciones.CountDocumentsAsync(a =>
                a.VueloId == vueloId && a.NumeroAsiento == asiento && (a.Estado == "PENDIENTE" || a.Estado == "CONFIRMADA"));
            Assert.Equal(1, activos);
        }

        [Fact(DisplayName = "CP-014 Datos obligatorios del pasajero (Alta)")]
        public async Task CP014_DatosObligatoriosPasajero()
        {
            var cliente = await Http.ConSesionAsync(_s, "counter");
            string doc = "98" + Random.Shared.Next(10000000, 99999999);
            await Http.EnviarFormularioAsync(cliente, "/Pasajeros/Create", "/Pasajeros/Create", new()
            {
                new("TipoDocumento.Codigo", "CEDULA"),
                new("NumeroDocumento", doc),
                new("Nombres", ""),
                new("Apellidos", "")
            });
            Assert.Equal(0, await _s.Mongo.Pasajeros.CountDocumentsAsync(p => p.NumeroDocumento == doc));
        }

        // ============================ RESERVAS ============================

        [Fact(DisplayName = "CP-015 Creación de reserva identificable y PENDIENTE (Crítica)")]
        public async Task CP015_CreacionReserva()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 4);
            var reserva = await ReservaAsync(id);

            Assert.NotNull(reserva);
            Assert.Equal("PENDIENTE", reserva!.Estado);
            Assert.False(string.IsNullOrWhiteSpace(reserva.CodigoReserva));
            Assert.NotNull(reserva.FechaExpiracion);
            var minutos = (reserva.FechaExpiracion!.Value - reserva.FechaCreacion).TotalMinutes;
            Assert.InRange(minutos, 19, 21); // DP-07 ajustada: 20 minutos
        }

        [Fact(DisplayName = "CP-016 Consulta de reservas propias (Alta)")]
        public async Task CP016_ReservasPropias()
        {
            var counter = await Http.ConSesionAsync(_s, "counter");
            var reservaAjena = await ReservaAsync(await ReservarAsync(counter, 5));
            Assert.NotNull(reservaAjena);

            var pasajero = await Http.ConSesionAsync(_s, "pasajero");
            var html = await (await pasajero.GetAsync("/Reservas")).Content.ReadAsStringAsync();
            Assert.DoesNotContain(reservaAjena!.CodigoReserva ?? "#sin-codigo#", html);
        }

        // ========================= COMPRAS Y PAGOS =========================

        [Fact(DisplayName = "CP-017 Compra con pago aprobado: estados coherentes (Crítica)")]
        public async Task CP017_PagoAprobado()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 6);
            await Http.PagarAsync(cliente, id, TarjetaAprobada);

            var compra = await CompraDeAsync(id);
            var reserva = await ReservaAsync(id);
            Assert.NotNull(compra);
            Assert.Equal("PAGADA", compra!.Estado);
            Assert.Equal("CONFIRMADA", reserva!.Estado);
            Assert.Contains(compra.Pagos, p => p.Estado == "APROBADO");
            var asignaciones = await _s.Mongo.Asignaciones.Find(a => a.ReservaId == reserva.Id).ToListAsync();
            Assert.All(asignaciones, a => Assert.Equal("CONFIRMADA", a.Estado));
        }

        [Fact(DisplayName = "CP-018 Pago rechazado: no se presenta como pagada (Crítica)")]
        public async Task CP018_PagoRechazado()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 7);
            await Http.PagarAsync(cliente, id, TarjetaRechazada);

            var compra = await CompraDeAsync(id);
            var reserva = await ReservaAsync(id);
            Assert.NotEqual("PAGADA", compra?.Estado);
            Assert.NotEqual("CONFIRMADA", reserva!.Estado);
        }

        [Fact(DisplayName = "CP-019 Cancelación: transición permitida y liberación de inventario (Alta)")]
        public async Task CP019_Cancelacion()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 0);
            Assert.False(string.IsNullOrEmpty(id), "No se pudo crear la reserva a cancelar.");
            await Http.EnviarFormularioAsync(cliente, $"/Reservas/Details/{id}", $"/Reservas/Cancelar/{id}", new());

            var reserva = await ReservaAsync(id);
            Assert.Equal("CANCELADA", reserva!.Estado);
            long retenidos = await _s.Mongo.Asignaciones.CountDocumentsAsync(a =>
                a.ReservaId == reserva.Id && (a.Estado == "PENDIENTE" || a.Estado == "CONFIRMADA"));
            Assert.Equal(0, retenidos);
        }

        // ============================ CHECK-IN ============================

        [Fact(DisplayName = "CP-020 Check-in válido (Alta)")]
        public async Task CP020_CheckInValido()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 1);
            await Http.PagarAsync(cliente, id, TarjetaAprobada);
            var asignacion = await _s.Mongo.Asignaciones.Find(a => a.ReservaId == ObjectId.Parse(id)).FirstOrDefaultAsync();
            Assert.NotNull(asignacion);

            await Http.EnviarFormularioAsync(cliente, $"/CheckIn/Iniciar/{asignacion!.Id}", $"/CheckIn/Confirmar/{asignacion.Id}", new());
            var actual = await _s.Mongo.Asignaciones.Find(a => a.Id == asignacion.Id).FirstOrDefaultAsync();
            Assert.Equal("COMPLETADO", actual.CheckIn?.Estado);
        }

        [Fact(DisplayName = "CP-021 Check-in no autorizado / no elegible (Crítica)")]
        public async Task CP021_CheckInNoAutorizado()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 2); // reserva PENDIENTE, sin pago
            var asignacion = await _s.Mongo.Asignaciones.Find(a => a.ReservaId == ObjectId.Parse(id)).FirstOrDefaultAsync();
            Assert.NotNull(asignacion);

            await Http.EnviarFormularioAsync(cliente, $"/CheckIn/Iniciar/{asignacion!.Id}", $"/CheckIn/Confirmar/{asignacion.Id}", new());
            var actual = await _s.Mongo.Asignaciones.Find(a => a.Id == asignacion.Id).FirstOrDefaultAsync();
            Assert.NotEqual("COMPLETADO", actual.CheckIn?.Estado);
        }

        [Fact(DisplayName = "CP-022 Consulta de comprobante (Alta)")]
        public async Task CP022_Comprobante()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 3);
            await Http.PagarAsync(cliente, id, TarjetaAprobada);
            var compra = await CompraDeAsync(id);
            Assert.NotNull(compra);
            var comprobante = compra!.Comprobantes.FirstOrDefault(c => c.Numero.StartsWith("ACAD-"));
            Assert.NotNull(comprobante);

            var html = await (await cliente.GetAsync($"/Compras/Comprobante/{compra.Id}?tipo={comprobante!.Tipo}"))
                .Content.ReadAsStringAsync();
            Assert.Contains(comprobante.Numero, html);
        }

        // ===================== COUNTER Y ADMINISTRACIÓN =====================

        [Fact(DisplayName = "CP-023 Asistencia desde counter (Alta)")]
        public async Task CP023_Counter()
        {
            var pasajero = await Http.ConSesionAsync(_s, "pasajero");
            var reserva = await ReservaAsync(await ReservarAsync(pasajero, 4));
            Assert.NotNull(reserva);

            var counter = await Http.ConSesionAsync(_s, "counter");
            var r = await counter.GetAsync($"/Reservas/Details/{reserva!.Id}");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Contains(reserva.CodigoReserva ?? "", await r.Content.ReadAsStringAsync());

            var prohibido = await counter.GetAsync("/Aeronaves/Create");
            Assert.Contains("AccessDenied", prohibido.Headers.Location?.ToString() ?? "");
        }

        [Fact(DisplayName = "CP-024 Gestión administrativa: actualización registrada (Alta)")]
        public async Task CP024_GestionAdministrativa()
        {
            var admin = await Http.ConSesionAsync(_s, "administrador");
            var p = P(5);
            await Http.EnviarFormularioAsync(admin, $"/Pasajeros/Edit/{p.Id}", $"/Pasajeros/Edit/{p.Id}", new()
            {
                new("TipoDocumento.Codigo", p.TipoDocumento.Codigo),
                new("NumeroDocumento", p.NumeroDocumento),
                new("Nombres", p.Nombres),
                new("Apellidos", p.Apellidos),
                new("FechaNacimiento", "1995-01-01"),
                new("Correo", p.Correo ?? ""),
                new("Telefono", "0991112233")
            });
            var actual = await _s.Mongo.Pasajeros.Find(x => x.Id == p.Id).FirstOrDefaultAsync();
            Assert.Equal("0991112233", actual.Telefono);
        }

        [Fact(DisplayName = "CP-025 Reporte de ocupación (Media)")]
        public async Task CP025_Reporte()
        {
            var admin = await Http.ConSesionAsync(_s, "administrador");
            var hoy = DateTime.Today.ToString("yyyy-MM-dd");
            var r = await admin.GetAsync($"/Reportes?desde={hoy}&hasta={DateTime.Today.AddDays(2):yyyy-MM-dd}");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        // ======================= INTEGRIDAD Y SEGURIDAD =======================

        [Fact(DisplayName = "CP-026 Integridad referencial: vuelo inexistente (Crítica)")]
        public async Task CP026_VueloInexistente()
        {
            var cliente = await Http.ConSesionAsync(_s, "counter");
            var inexistente = ObjectId.GenerateNewId();
            var r = await Http.CrearReservaAsync(cliente, inexistente, new[] { (P(0).Id, 1) });

            Assert.NotEqual(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Equal(0, await _s.Mongo.Asignaciones.CountDocumentsAsync(a => a.VueloId == inexistente));
        }

        [Fact(DisplayName = "CP-027 Validación en servidor sin navegador (Crítica)")]
        public async Task CP027_ValidacionServidor()
        {
            var cliente = await Http.ConSesionAsync(_s, "counter");
            await Http.EnviarFormularioAsync(cliente, "/Pasajeros/Create", "/Pasajeros/Create", new()
            {
                new("TipoDocumento.Codigo", "CEDULA"),
                new("NumeroDocumento", "ABC"),
                new("Nombres", "PRUEBA-INVALIDO"),
                new("Apellidos", "XUNIT"),
                new("FechaNacimiento", DateTime.Today.AddYears(1).ToString("yyyy-MM-dd"))
            });
            Assert.Equal(0, await _s.Mongo.Pasajeros.CountDocumentsAsync(p => p.NumeroDocumento == "ABC"));
        }

        [Fact(DisplayName = "CP-028 Solicitud repetida no duplica la compra (Crítica)")]
        public async Task CP028_SolicitudRepetida()
        {
            var cliente = await Http.ConSesionAsync(_s, "pasajero");
            var id = await ReservarAsync(cliente, 6);
            string clave = Guid.NewGuid().ToString();
            await Http.PagarAsync(cliente, id, TarjetaAprobada, clave);
            await Http.PagarAsync(cliente, id, TarjetaAprobada, clave);

            var compras = await _s.Mongo.Compras.Find(c => c.ReservaId == ObjectId.Parse(id)).ToListAsync();
            Assert.Single(compras);
            Assert.Single(compras[0].Pagos, p => p.Estado == "APROBADO");
            Assert.Single(compras[0].Comprobantes, c => c.Numero.StartsWith("ACAD-"));
        }

        // ================= PRUEBAS MANUALES (con evidencia) =================

        [Fact(DisplayName = "CP-029 Diseño adaptable (Alta)", Skip = "Prueba manual: ver Pruebas/Casos_Manuales.md y capturas en Evidencias.")]
        public void CP029_DisenoAdaptable() { }

        [Fact(DisplayName = "CP-030 Accesibilidad básica (Media)", Skip = "Prueba manual: ver Pruebas/Casos_Manuales.md y capturas en Evidencias.")]
        public void CP030_Accesibilidad() { }

        [Fact(DisplayName = "CP-031 Restauración de respaldo (Crítica)", Skip = "Prueba manual: mongodump/mongorestore, ver Pruebas/Casos_Manuales.md.")]
        public void CP031_Restauracion() { }

        [Fact(DisplayName = "CP-032 Trazabilidad: registro de auditoría (Alta)")]
        public void CP032_Trazabilidad()
        {
            var tipo = typeof(RegistroAuditoriaFilter);
            bool esFiltro = typeof(IAsyncActionFilter).IsAssignableFrom(tipo) || typeof(IActionFilter).IsAssignableFrom(tipo);
            Assert.True(esFiltro, "RegistroAuditoriaFilter no implementa un filtro de acción: no se registra actor, fecha, operación ni resultado.");
        }
    }
}
