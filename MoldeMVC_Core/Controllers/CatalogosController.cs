using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using MoldeMVC_Core.Data;
using MoldeMVC_Core.Models;

namespace MoldeMVC_Core.Controllers
{
    [Authorize(Roles = "Superusuario,Administrador")]
    public class CatalogosController : Controller
    {
        private readonly MongoDbContext _context;

        public CatalogosController(MongoDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? buscar)
        {
            var datos = await _context.Catalogos
                .Find(Builders<Catalogo>.Filter.Empty)
                .SortBy(x => x.Tipo)
                .ThenBy(x => x.Codigo)
                .ToListAsync();

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                buscar = buscar.Trim();
                datos = datos.Where(x =>
                    (x.Tipo ?? string.Empty).Contains(buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Codigo ?? string.Empty).Contains(buscar, StringComparison.OrdinalIgnoreCase) ||
                    (x.Descripcion ?? string.Empty).Contains(buscar, StringComparison.OrdinalIgnoreCase))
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

            var dato = await _context.Catalogos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
        }

        [HttpGet]
        public IActionResult Create()
        {
            return View(new Catalogo());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Catalogo modelo)
        {
            Normalizar(modelo);

            if (!ModelState.IsValid)
                return View(modelo);

            bool duplicado = await _context.Catalogos
                .Find(x => x.Tipo == modelo.Tipo && x.Codigo == modelo.Codigo)
                .AnyAsync();

            if (duplicado)
            {
                ModelState.AddModelError(nameof(modelo.Codigo),
                    "Ya existe un catálogo con ese tipo y código.");
                return View(modelo);
            }

            try
            {
                modelo.Id = ObjectId.GenerateNewId();
                await _context.Catalogos.InsertOneAsync(modelo);
                TempData["Mensaje"] = "El registro del catálogo se creó correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(string.Empty,
                    "No se pudo guardar el catálogo. Verifica la conexión con MongoDB.");
                return View(modelo);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Catalogos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            return dato == null ? NotFound() : View(dato);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, Catalogo modelo)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var existente = await _context.Catalogos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (existente == null)
                return NotFound();

            modelo.Id = objectId;
            Normalizar(modelo);

            if (!ModelState.IsValid)
                return View(modelo);

            bool duplicado = await _context.Catalogos
                .Find(x => x.Id != objectId &&
                           x.Tipo == modelo.Tipo &&
                           x.Codigo == modelo.Codigo)
                .AnyAsync();

            if (duplicado)
            {
                ModelState.AddModelError(nameof(modelo.Codigo),
                    "Otro catálogo ya utiliza ese tipo y código.");
                return View(modelo);
            }

            try
            {
                var resultado = await _context.Catalogos.ReplaceOneAsync(
                    x => x.Id == objectId, modelo);

                if (resultado.MatchedCount == 0)
                    return NotFound();

                TempData["Mensaje"] = "El catálogo se actualizó correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoException)
            {
                ModelState.AddModelError(string.Empty,
                    "No se pudo actualizar el catálogo. Verifica la conexión con MongoDB.");
                return View(modelo);
            }
        }

        [HttpGet]
        public async Task<IActionResult> Delete(string id)
        {
            if (!ObjectId.TryParse(id, out var objectId))
                return NotFound();

            var dato = await _context.Catalogos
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

            var dato = await _context.Catalogos
                .Find(x => x.Id == objectId)
                .FirstOrDefaultAsync();

            if (dato == null)
                return NotFound();

            // Los métodos y marcas de pago se desactivan para no romper
            // el proceso de compras ni borrar catálogos utilizados.
            if (string.Equals(dato.Tipo, "MetodoPago", StringComparison.OrdinalIgnoreCase))
            {
                await _context.Catalogos.UpdateOneAsync(
                    x => x.Id == objectId,
                    Builders<Catalogo>.Update.Set(x => x.Activo, false));

                TempData["Mensaje"] = "El método de pago se desactivó y se conservó su registro.";
            }
            else if (string.Equals(dato.Tipo, "MarcaTarjeta", StringComparison.OrdinalIgnoreCase))
            {
                await _context.Catalogos.UpdateOneAsync(
                    x => x.Id == objectId,
                    Builders<Catalogo>.Update.Set(x => x.Activa, false));

                TempData["Mensaje"] = "La marca de tarjeta se desactivó y se conservó su registro.";
            }
            else
            {
                await _context.Catalogos.DeleteOneAsync(x => x.Id == objectId);
                TempData["Mensaje"] = "El catálogo se eliminó correctamente.";
            }

            return RedirectToAction(nameof(Index));
        }

        private static void Normalizar(Catalogo modelo)
        {
            modelo.Tipo = (modelo.Tipo ?? string.Empty).Trim();
            modelo.Codigo = (modelo.Codigo ?? string.Empty).Trim();
            modelo.Descripcion = (modelo.Descripcion ?? string.Empty).Trim();
            modelo.EstadoVisual = modelo.EstadoVisual?.Trim();
            modelo.PrefijosReferencia = modelo.PrefijosReferencia?.Trim();
            modelo.RutaLogo = modelo.RutaLogo?.Trim();
        }
    }
}
