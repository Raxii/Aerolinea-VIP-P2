using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize(Roles = "Superusuario,Administrador")]
    public class DatosEmisorController : Controller
    {
        private readonly MongoDbContext _context;

        public DatosEmisorController(MongoDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            var datos = await _context.DatosEmisor
                .Find(Builders<DatosEmisor>.Filter.Empty)
                .SortBy(x => x.NombreComercial)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();
                datos = datos.Where(x =>
                    (x.NombreComercial ?? string.Empty).Contains(buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Identificacion ?? string.Empty).Contains(buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Correo ?? string.Empty).Contains(buscar, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            ViewBag.Buscar = buscar;
            return View(datos);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.DatosEmisor
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new DatosEmisor());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(DatosEmisor modelo)
        {
            Normalizar(modelo);

            if (!ModelState.IsValid)
                return View(modelo);

            bool duplicado = await _context.DatosEmisor
                .Find(x => x.Identificacion == modelo.Identificacion)
                .AnyAsync();

            if (duplicado)
            {
                ModelState.AddModelError(nameof(modelo.Identificacion),
                    "Ya existe un emisor registrado con esa identificación.");
                return View(modelo);
            }

            try
            {
                int ultimoIdSql = await _context.DatosEmisor
                    .Find(Builders<DatosEmisor>.Filter.Empty)
                    .SortByDescending(x => x.IdSql)
                    .Project(x => x.IdSql)
                    .FirstOrDefaultAsync();

                modelo.Id = ObjectId.GenerateNewId();
                modelo.IdSql = ultimoIdSql + 1;

                await _context.DatosEmisor.InsertOneAsync(modelo);
                TempData["Mensaje"] = "Los datos del emisor se registraron correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(string.Empty,
                    "No se pudieron guardar los datos del emisor. Verifica la conexión con MongoDB.");
                return View(modelo);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.DatosEmisor
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, DatosEmisor modelo)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var existente = await _context.DatosEmisor
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (existente == null)
                return NotFound();

            Normalizar(modelo);

            if (!ModelState.IsValid)
            {
                modelo.Id = objectId;
                modelo.IdSql = existente.IdSql;
                return View(modelo);
            }

            bool duplicado = await _context.DatosEmisor
                .Find(x => x.Id != objectId && x.Identificacion == modelo.Identificacion)
                .AnyAsync();

            if (duplicado)
            {
                ModelState.AddModelError(nameof(modelo.Identificacion),
                    "Otro emisor ya utiliza esa identificación.");
                modelo.Id = objectId;
                modelo.IdSql = existente.IdSql;
                return View(modelo);
            }

            try
            {
                // Se conserva el IdSql original: no se expone ni se edita desde la vista.
                modelo.Id = objectId;
                modelo.IdSql = existente.IdSql;

                var resultado = await _context.DatosEmisor.ReplaceOneAsync(
                    x => x.Id == objectId, modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "Los datos del emisor se actualizaron correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(string.Empty,
                    "No se pudieron actualizar los datos del emisor. Verifica la conexión con MongoDB.");
                modelo.Id = objectId;
                modelo.IdSql = existente.IdSql;
                return View(modelo);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.DatosEmisor
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var resultado = await _context.DatosEmisor.DeleteOneAsync(x => x.Id == objectId);

            if (resultado.DeletedCount == 0)
                return NotFound();

            TempData["Mensaje"] = "Los datos del emisor se eliminaron correctamente.";
            return RedirectToAction(nameof(Index));
        }

        private static void Normalizar(DatosEmisor modelo)
        {
            modelo.NombreComercial = (modelo.NombreComercial ?? string.Empty).Trim();
            modelo.Identificacion = (modelo.Identificacion ?? string.Empty).Trim();
            modelo.Direccion = (modelo.Direccion ?? string.Empty).Trim();
            modelo.Telefono = modelo.Telefono?.Trim();
            modelo.Correo = modelo.Correo?.Trim();
            modelo.LeyendaComprobante = (modelo.LeyendaComprobante ?? string.Empty).Trim();
        }
    }
}
