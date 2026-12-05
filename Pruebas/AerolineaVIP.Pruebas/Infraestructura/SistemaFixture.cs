using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;
using MoldeMVC_Core.Utilitarios.ReglasNegocio;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace AerolineaVIP.Pruebas.Infraestructura
{
    // Fábrica que levanta la aplicación real en memoria (mismas bases locales:
    // SQL Server para Identity y MongoDB AerolineaVIP_MongoBD).
    public class FabricaAplicacion : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
        }
    }

    [CollectionDefinition("Sistema")]
    public class ColeccionSistema : ICollectionFixture<SistemaFixture>
    {
    }

    // Prepara datos de prueba (prefijo PRUEBA-) y los elimina al terminar.
    // No se modifica la estructura de la base: solo se insertan y borran documentos.
    public class SistemaFixture : IAsyncLifetime
    {
        public FabricaAplicacion Fabrica { get; } = new();
        public MongoDbContext Mongo => Fabrica.Services.GetRequiredService<MongoDbContext>();

        // Vuelo de prueba que sale en 3 horas (dentro de la ventana de check-in).
        public Vuelo VueloPrueba { get; private set; } = new();
        public Aeronave AeronavePrueba { get; private set; } = new();
        public List<Pasajero> PasajerosPrueba { get; } = new();
        private Vuelo _vueloBase = new();

        // Cada caso usa su propio vuelo para no agotar los siete asientos.
        public Task<Vuelo> NuevoVueloAsync() => CrearVueloAsync(_vueloBase, DateTime.Now.AddHours(3));

        private readonly List<ObjectId> _vuelosCreados = new();
        private readonly List<string> _usuariosCreados = new();

        public async Task InitializeAsync()
        {
            // Se inicia el host (aplica migraciones/semillas existentes del proyecto).
            _ = Fabrica.Server;

            var aeronaves = await Mongo.Aeronaves.Find(_ => true).ToListAsync();
            AeronavePrueba = aeronaves.FirstOrDefault(a =>
                    ReglasReservas.AeronaveEstaOperativa(a) && a.DistribucionAsientosValida()
                    && a.Asientos.Count == a.Modelo.CapacidadAsientos)
                ?? throw new InvalidOperationException("No existe una aeronave operativa con distribución válida en la base.");

            var vueloBase = await Mongo.Vuelos.Find(v => v.Aeronave != null).FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("No existen vuelos con aeronave en la base.");

            _vueloBase = vueloBase;
            VueloPrueba = await CrearVueloAsync(vueloBase, DateTime.Now.AddHours(3));

            for (int i = 0; i < 8; i++)
                PasajerosPrueba.Add(await CrearPasajeroAsync(i));
        }

        public async Task<Vuelo> CrearVueloAsync(Vuelo baseVuelo, DateTime salidaAproximada)
        {
            var ahora = ReglasReservas.AhoraEcuador();
            var salida = ahora.AddHours((salidaAproximada - DateTime.Now).TotalHours);
            salida = new DateTime(salida.Year, salida.Month, salida.Day, salida.Hour, salida.Minute, 0);
            var llegada = salida.AddHours(1);
            int siguiente = (await Mongo.Vuelos.Find(_ => true).SortByDescending(v => v.IdSql)
                .Limit(1).FirstOrDefaultAsync())?.IdSql + 1 ?? 1;

            var vuelo = new Vuelo
            {
                Id = ObjectId.GenerateNewId(),
                IdSql = siguiente,
                FechaOperacion = DateTime.SpecifyKind(salida.Date, DateTimeKind.Utc),
                Estado = "PROGRAMADO",
                Ruta = baseVuelo.Ruta,
                Frecuencia = new FrecuenciaVuelo
                {
                    IdSql = baseVuelo.Frecuencia.IdSql,
                    DiaSemana = salida.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)salida.DayOfWeek,
                    HoraSalida = salida.ToString("HH:mm"),
                    HoraLlegada = llegada.ToString("HH:mm")
                },
                Aeronave = new AeronaveVuelo
                {
                    AeronaveId = AeronavePrueba.Id,
                    Matricula = AeronavePrueba.Matricula,
                    Modelo = AeronavePrueba.Modelo.Nombre,
                    Fabricante = AeronavePrueba.Modelo.Fabricante,
                    CapacidadAsientos = AeronavePrueba.Modelo.CapacidadAsientos
                }
            };
            await Mongo.Vuelos.InsertOneAsync(vuelo);
            _vuelosCreados.Add(vuelo.Id);
            return vuelo;
        }

        private async Task<Pasajero> CrearPasajeroAsync(int indice)
        {
            int siguiente = (await Mongo.Pasajeros.Find(_ => true).SortByDescending(p => p.IdSql)
                .Limit(1).FirstOrDefaultAsync())?.IdSql + 1 ?? 1;
            var pasajero = new Pasajero
            {
                Id = ObjectId.GenerateNewId(),
                IdSql = siguiente,
                TipoDocumento = new TipoDocumentoPasajero { Codigo = "CEDULA", Descripcion = "Cédula" },
                NumeroDocumento = "99" + Random.Shared.Next(10000000, 99999999).ToString(),
                Nombres = "PRUEBA-" + indice,
                Apellidos = "XUNIT",
                FechaNacimiento = new DateTime(1995, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Correo = $"prueba{indice}@aerolineavip.test",
                Telefono = "0990000000",
                FechaRegistro = DateTime.UtcNow
            };
            await Mongo.Pasajeros.InsertOneAsync(pasajero);
            return pasajero;
        }

        public void RegistrarUsuarioCreado(string userName) => _usuariosCreados.Add(userName);

        public async Task DisposeAsync()
        {
            foreach (var vueloId in _vuelosCreados)
            {
                var asignaciones = await Mongo.Asignaciones.Find(a => a.VueloId == vueloId).ToListAsync();
                var reservas = asignaciones.Select(a => a.ReservaId).Distinct().ToList();
                await Mongo.Asignaciones.DeleteManyAsync(a => a.VueloId == vueloId);
                await Mongo.Compras.DeleteManyAsync(c => reservas.Contains(c.ReservaId));
                await Mongo.Reservas.DeleteManyAsync(r => reservas.Contains(r.Id));
                await Mongo.Vuelos.DeleteOneAsync(v => v.Id == vueloId);
            }
            var pasajeros = PasajerosPrueba.Select(p => p.Id).ToList();
            await Mongo.Pasajeros.DeleteManyAsync(p => pasajeros.Contains(p.Id));
            await Mongo.Pasajeros.DeleteManyAsync(p => p.Nombres.StartsWith("PRUEBA-"));

            using (var scope = Fabrica.Services.CreateScope())
            {
                var usuarios = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
                foreach (var nombre in _usuariosCreados)
                {
                    var usuario = await usuarios.FindByNameAsync(nombre);
                    if (usuario != null)
                        await usuarios.DeleteAsync(usuario);
                }
            }
            await Fabrica.DisposeAsync();
        }
    }

    // Utilidades HTTP: inicio de sesión, token antifalsificación y envío de formularios.
    public static class Http
    {
        public const string Clave = "123";

        public static HttpClient Cliente(SistemaFixture sistema) =>
            sistema.Fabrica.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true,
                BaseAddress = new Uri("https://localhost")
            });

        public static async Task<HttpClient> ConSesionAsync(SistemaFixture sistema, string usuario, string clave = Clave)
        {
            var cliente = Cliente(sistema);
            var respuesta = await IniciarSesionAsync(cliente, usuario, clave);
            if (respuesta.StatusCode != HttpStatusCode.Redirect && respuesta.StatusCode != HttpStatusCode.Found)
                throw new InvalidOperationException($"No se pudo iniciar sesión con {usuario}.");
            return cliente;
        }

        public static Task<HttpResponseMessage> IniciarSesionAsync(HttpClient cliente, string usuario, string clave) =>
            EnviarFormularioAsync(cliente, "/Identity/Account/Login", "/Identity/Account/Login",
                new()
                {
                    new("Input.UserName", usuario),
                    new("Input.Password", clave),
                    new("Input.RememberMe", "false")
                });

        public static string Token(string html)
        {
            var m = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : string.Empty;
        }

        public static string PrimeraOpcion(string html, string idSelect)
        {
            var bloque = Regex.Match(html, $"<select[^>]*id=\"{idSelect}\"[^>]*>(.*?)</select>", RegexOptions.Singleline);
            if (!bloque.Success) return string.Empty;
            foreach (Match op in Regex.Matches(bloque.Groups[1].Value, "value=\"([^\"]*)\""))
                if (!string.IsNullOrWhiteSpace(op.Groups[1].Value))
                    return op.Groups[1].Value;
            return string.Empty;
        }

        public static string ValorOculto(string html, string nombre)
        {
            var m = Regex.Match(html, $"name=\"{nombre}\"[^>]*value=\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : string.Empty;
        }

        public static async Task<HttpResponseMessage> EnviarFormularioAsync(HttpClient cliente, string paginaFormulario,
            string accion, List<KeyValuePair<string, string>> campos)
        {
            var html = await (await cliente.GetAsync(paginaFormulario)).Content.ReadAsStringAsync();
            campos.Add(new("__RequestVerificationToken", Token(html)));
            return await cliente.PostAsync(accion, new FormUrlEncodedContent(campos));
        }

        public static string IdDesdeRedireccion(HttpResponseMessage respuesta)
        {
            var destino = respuesta.Headers.Location?.ToString() ?? string.Empty;
            var m = Regex.Match(destino, "([0-9a-f]{24})");
            return m.Success ? m.Groups[1].Value : string.Empty;
        }

        public static Task<HttpResponseMessage> CrearReservaAsync(HttpClient cliente, ObjectId vueloId,
            IList<(ObjectId pasajeroId, int asiento)> items)
        {
            var campos = new List<KeyValuePair<string, string>>
            {
                new("vueloId", vueloId.ToString()),
                new("cantidadPasajeros", items.Count.ToString())
            };
            for (int i = 0; i < items.Count; i++)
            {
                campos.Add(new($"pasajerosSeleccionados[{i}]", items[i].pasajeroId.ToString()));
                campos.Add(new($"asientosSeleccionados[{i}]", items[i].asiento.ToString()));
            }
            return EnviarFormularioAsync(cliente, $"/Reservas/Create?vueloId={vueloId}", "/Reservas/Create", campos);
        }

        public static async Task<HttpResponseMessage> PagarAsync(HttpClient cliente, string reservaId, string numeroTarjeta,
            string? claveFija = null)
        {
            var html = await (await cliente.GetAsync($"/Compras/Pagar?reservaId={reservaId}")).Content.ReadAsStringAsync();
            var campos = new List<KeyValuePair<string, string>>
            {
                new("reservaId", reservaId),
                new("claveIdempotencia", claveFija ?? ValorOculto(html, "claveIdempotencia")),
                new("MetodoPago", PrimeraOpcion(html, "MetodoPago")),
                new("MarcaTarjeta", PrimeraOpcion(html, "MarcaTarjeta")),
                new("numeroTarjeta", numeroTarjeta),
                new("NombreTitular", "PRUEBA TITULAR"),
                new("__RequestVerificationToken", Token(html))
            };
            return await cliente.PostAsync("/Compras/Pagar", new FormUrlEncodedContent(campos));
        }
    }
}
