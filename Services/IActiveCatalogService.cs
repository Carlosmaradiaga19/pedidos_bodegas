using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public interface IActiveCatalogService
{
    Task<List<ProductQuantityInput>> GetProductosActivosAsync(CancellationToken cancellationToken = default);
    Task<List<string>> GetBodegasActivasAsync(CancellationToken cancellationToken = default);
    void InvalidateProducts();
    void InvalidateBodegas();
}
