using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Controllers.Api;

[ApiController]
[Authorize(Roles = "admin,supervisor,comprador")]
[Route("api/reports")]
[IgnoreAntiforgeryToken]
public class ReportsApiController : ControllerBase
{
    private readonly AppDbContext _db;

    public ReportsApiController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet("providers")]
    public async Task<IActionResult> Providers([FromQuery] string? bodega, [FromQuery] string? estado, [FromQuery] string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var (isAdmin, scopedBodegas) = await GetScopeAsync(cancellationToken);

        var query = _db.OrderDetails.AsNoTracking().Include(x => x.Order).AsQueryable();
        if (!isAdmin) query = query.Where(x => scopedBodegas.Contains(x.Order!.Bodega));
        if (!string.IsNullOrWhiteSpace(bodega)) query = query.Where(x => x.Order!.Bodega == bodega);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Order!.Estado == estado);
        if (archivo == "activos") query = query.Where(x => !x.Order!.Archivado);
        else if (archivo == "archivados") query = query.Where(x => x.Order!.Archivado);

        var data = await query.GroupBy(x => string.IsNullOrWhiteSpace(x.Proveedor) ? "Sin proveedor" : x.Proveedor)
            .Select(g => new
            {
                Proveedor = g.Key,
                TotalPedidos = g.Select(x => x.OrderId).Distinct().Count(),
                TotalCantidad = g.Sum(x => x.Cantidad),
                TotalCosto = g.Sum(x => x.Cantidad * x.PrecioCosto)
            })
            .OrderByDescending(x => x.TotalCosto)
            .ToListAsync(cancellationToken);

        return Ok(data);
    }

    [HttpGet("products")]
    public async Task<IActionResult> Products([FromQuery] string? bodega, [FromQuery] string? estado, [FromQuery] string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var (isAdmin, scopedBodegas) = await GetScopeAsync(cancellationToken);

        var query = _db.OrderDetails.AsNoTracking().Include(x => x.Order).AsQueryable();
        if (!isAdmin) query = query.Where(x => scopedBodegas.Contains(x.Order!.Bodega));
        if (!string.IsNullOrWhiteSpace(bodega)) query = query.Where(x => x.Order!.Bodega == bodega);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Order!.Estado == estado);
        if (archivo == "activos") query = query.Where(x => !x.Order!.Archivado);
        else if (archivo == "archivados") query = query.Where(x => x.Order!.Archivado);

        var data = await query.GroupBy(x => new { x.Codigo, x.Producto, x.Proveedor })
            .Select(g => new
            {
                g.Key.Codigo,
                g.Key.Producto,
                g.Key.Proveedor,
                TotalPedidos = g.Select(x => x.OrderId).Distinct().Count(),
                TotalCantidad = g.Sum(x => x.Cantidad),
                PrecioCosto = g.Average(x => x.PrecioCosto),
                TotalCosto = g.Sum(x => x.Cantidad * x.PrecioCosto)
            })
            .OrderByDescending(x => x.TotalCosto)
            .ToListAsync(cancellationToken);

        return Ok(data);
    }

    private async Task<(bool isAdmin, List<string> scopedBodegas)> GetScopeAsync(CancellationToken cancellationToken)
    {
        if (User.IsInRole("admin")) return (true, new List<string>());
        var username = User.Identity?.Name ?? "";
        var user = await _db.Users.AsNoTracking()
            .Include(x => x.BodegasAsignadas).ThenInclude(x => x.Bodega)
            .FirstOrDefaultAsync(x => x.Username == username, cancellationToken);
        var bodegas = user?.BodegasAsignadas.Where(x => x.Bodega != null && x.Bodega.Activa).Select(x => x.Bodega!.Nombre).Distinct().ToList() ?? new();
        return (false, bodegas);
    }
}
