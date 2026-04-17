using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public class ActiveCatalogService : IActiveCatalogService
{
    private const string ProductosKey = "catalogo.productos.activos";
    private const string BodegasKey = "catalogo.bodegas.activas";

    private readonly IMemoryCache _cache;
    private readonly AppDbContext _db;

    public ActiveCatalogService(IMemoryCache cache, AppDbContext db)
    {
        _cache = cache;
        _db = db;
    }

    public Task<List<ProductQuantityInput>> GetProductosActivosAsync(CancellationToken cancellationToken = default) =>
        _cache.GetOrCreateAsync(ProductosKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            entry.SlidingExpiration = TimeSpan.FromMinutes(2);
            return await _db.Products
                .AsNoTracking()
                .Where(x => x.Estado == ProductStates.Activo)
                .OrderBy(x => x.Producto)
                .Select(x => new ProductQuantityInput
                {
                    ProductId = x.Id,
                    Codigo = x.Codigo,
                    Producto = x.Producto,
                    Proveedor = x.Proveedor,
                    PrecioCosto = x.PrecioCosto,
                    Estado = x.Estado,
                    Cantidad = 0
                })
                .ToListAsync(cancellationToken);
        })!;

    public Task<List<string>> GetBodegasActivasAsync(CancellationToken cancellationToken = default) =>
        _cache.GetOrCreateAsync(BodegasKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            entry.SlidingExpiration = TimeSpan.FromMinutes(5);
            return await _db.Bodegas
                .AsNoTracking()
                .Where(x => x.Activa)
                .OrderBy(x => x.Nombre)
                .Select(x => x.Nombre)
                .ToListAsync(cancellationToken);
        })!;

    public void InvalidateProducts() => _cache.Remove(ProductosKey);
    public void InvalidateBodegas() => _cache.Remove(BodegasKey);
}
