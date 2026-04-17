using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Models;
using PedidosBodegasNetFull.Services;

namespace PedidosBodegasNetFull.Controllers.Api;

[ApiController]
[Authorize]
[Route("api/catalog")]
[IgnoreAntiforgeryToken]
public class CatalogApiController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IActiveCatalogService _catalogService;

    public CatalogApiController(AppDbContext db, IActiveCatalogService catalogService)
    {
        _db = db;
        _catalogService = catalogService;
    }

    [HttpGet("bodegas")]
    public async Task<IActionResult> GetBodegas([FromQuery] bool soloActivas = true, CancellationToken cancellationToken = default)
    {
        var query = _db.Bodegas.AsNoTracking();
        if (soloActivas) query = query.Where(x => x.Activa);
        var data = await query.OrderBy(x => x.Nombre).ToListAsync(cancellationToken);
        return Ok(data.Select(x => x.ToApi()));
    }

    [HttpPost("bodegas")]
    [Authorize(Roles = "admin")]
    public async Task<IActionResult> CreateBodega(ApiBodegaUpsertRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var nombre = request.Nombre.Trim();
        if (await _db.Bodegas.AnyAsync(x => x.Nombre.ToLower() == nombre.ToLower(), cancellationToken))
            return Conflict(new { message = "Ya existe una bodega con ese nombre." });

        var entity = new BodegaConfig { Nombre = nombre, Activa = request.Activa };
        _db.Bodegas.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(GetBodegas), new { id = entity.Id }, entity.ToApi());
    }

    [HttpGet("productos")]
    public async Task<IActionResult> GetProductos([FromQuery] string? estado, [FromQuery] string? search, CancellationToken cancellationToken)
    {
        IQueryable<Product> query;
        if (string.IsNullOrWhiteSpace(estado) || estado.Equals(ProductStates.Activo, StringComparison.OrdinalIgnoreCase))
        {
            var activos = await _catalogService.GetProductosActivosAsync(cancellationToken);
            var data = activos.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = search.Trim().ToLower();
                data = data.Where(x => x.Codigo.ToLower().Contains(q) || x.Producto.ToLower().Contains(q) || x.Proveedor.ToLower().Contains(q));
            }
            return Ok(data.Select(x => new { x.ProductId, x.Codigo, x.Producto, x.Proveedor, x.PrecioCosto, x.Estado, x.Cantidad, x.SubtotalCosto }));
        }

        query = _db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(estado))
            query = query.Where(x => x.Estado == estado);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim().ToLower();
            query = query.Where(x => x.Codigo.ToLower().Contains(q) || x.Producto.ToLower().Contains(q) || x.Proveedor.ToLower().Contains(q));
        }
        var products = await query.OrderBy(x => x.Producto).ToListAsync(cancellationToken);
        return Ok(products.Select(x => x.ToApi()));
    }

    [HttpPost("productos")]
    [Authorize(Roles = "admin")]
    public async Task<IActionResult> CreateProducto(ApiProductUpsertRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var codigo = request.Codigo.Trim();
        if (await _db.Products.AnyAsync(x => x.Codigo.ToLower() == codigo.ToLower(), cancellationToken))
            return Conflict(new { message = "Ya existe un producto con ese código." });

        var entity = new Product
        {
            Codigo = codigo,
            Producto = request.Producto.Trim(),
            Proveedor = request.Proveedor.Trim(),
            PrecioCosto = request.PrecioCosto,
            Estado = NormalizeState(request.Estado)
        };
        _db.Products.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateProducts();
        return Created($"/api/catalog/productos/{entity.Id}", entity.ToApi());
    }

    [HttpPut("productos/{id:int}")]
    [Authorize(Roles = "admin")]
    public async Task<IActionResult> UpdateProducto(int id, ApiProductUpsertRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var entity = await _db.Products.FindAsync([id], cancellationToken);
        if (entity == null) return NotFound(new { message = "Producto no encontrado." });

        var codigo = request.Codigo.Trim();
        if (await _db.Products.AnyAsync(x => x.Id != id && x.Codigo.ToLower() == codigo.ToLower(), cancellationToken))
            return Conflict(new { message = "Ya existe otro producto con ese código." });

        entity.Codigo = codigo;
        entity.Producto = request.Producto.Trim();
        entity.Proveedor = request.Proveedor.Trim();
        entity.PrecioCosto = request.PrecioCosto;
        entity.Estado = NormalizeState(request.Estado);
        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateProducts();
        return Ok(entity.ToApi());
    }

    private static string NormalizeState(string? value)
    {
        return ProductStates.All.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? ProductStates.Activo;
    }
}
