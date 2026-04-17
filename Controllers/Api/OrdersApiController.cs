using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;
using PedidosBodegasNetFull.Services;

namespace PedidosBodegasNetFull.Controllers.Api;

[ApiController]
[Authorize]
[Route("api/orders")]
[IgnoreAntiforgeryToken]
public class OrdersApiController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IOrderNotificationDispatcher _notificationDispatcher;

    public OrdersApiController(AppDbContext db, IOrderNotificationDispatcher notificationDispatcher)
    {
        _db = db;
        _notificationDispatcher = notificationDispatcher;
    }

    [HttpPost]
    [Authorize(Roles = "bodega")]
    [EnableRateLimiting("order-post")]
    public async Task<IActionResult> Create(ApiOrderCreateRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var bodegaUsuario = User.FindFirst("Bodega")?.Value ?? "";
        if (string.IsNullOrWhiteSpace(bodegaUsuario))
            return BadRequest(new { message = "No se pudo identificar la bodega del usuario." });

        var bodegaActiva = await _db.Bodegas.AsNoTracking().AnyAsync(x => x.Activa && x.Nombre == bodegaUsuario, cancellationToken);
        if (!bodegaActiva)
            return BadRequest(new { message = "La bodega asignada al usuario está inactiva o no existe." });

        var detalles = (request.Detalles ?? new()).Where(x => x.ProductId > 0 && x.Cantidad > 0)
            .GroupBy(x => x.ProductId)
            .Select(g => new { ProductId = g.Key, Cantidad = g.Sum(x => x.Cantidad) })
            .ToList();

        if (detalles.Count == 0)
            return BadRequest(new { message = "Debes enviar al menos un producto con cantidad mayor a cero." });

        var ids = detalles.Select(x => x.ProductId).Distinct().ToList();
        var productos = await _db.Products.Where(x => ids.Contains(x.Id) && x.Estado == ProductStates.Activo)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        if (productos.Count == 0)
            return BadRequest(new { message = "No hay productos activos válidos para procesar el pedido." });

        var prioridad = DbInitializer.Prioridades.Contains(request.Prioridad ?? "") ? request.Prioridad : "media";
        var order = new Order
        {
            Bodega = bodegaUsuario,
            FechaSolicitud = request.Fecha == default ? DateTime.Today : request.Fecha.Date,
            CreadoEn = DateTime.Now,
            Estado = "pendiente",
            Observaciones = (request.Observaciones ?? "").Trim(),
            Prioridad = prioridad ?? "media",
            FechaEntregaEstimada = request.FechaEntregaEstimada,
            Aprobado = false,
            AprobadoPor = "",
            CreadoPorUsername = User.Identity?.Name ?? ""
        };

        foreach (var item in detalles)
        {
            if (!productos.TryGetValue(item.ProductId, out var producto))
                continue;

            order.Items.Add(new OrderDetail
            {
                ProductId = producto.Id,
                Codigo = producto.Codigo,
                Producto = producto.Producto,
                Proveedor = producto.Proveedor,
                PrecioCosto = producto.PrecioCosto,
                Cantidad = item.Cantidad
            });
        }

        if (order.Items.Count == 0)
            return BadRequest(new { message = "No se pudo construir el pedido con los productos seleccionados." });

        _db.Orders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = order.CreadoPorUsername,
            Accion = "api_pedido_creado",
            Detalle = $"Pedido #{order.Id} enviado por {bodegaUsuario} con {order.Items.Count} líneas."
        });
        await _db.SaveChangesAsync(cancellationToken);

        var username = User.Identity?.Name ?? "";
        var bodegaEmail = await _db.Users.AsNoTracking().Where(x => x.Username == username).Select(x => x.Email).FirstOrDefaultAsync(cancellationToken) ?? "";
        var notificationResult = await _notificationDispatcher.NotifyOrderReceivedAsync(order.Id, bodegaEmail, cancellationToken);

        await _db.Entry(order).Collection(x => x.Items).LoadAsync(cancellationToken);
        return Ok(new
        {
            message = notificationResult.Success
                ? "Pedido creado correctamente. Correo enviado."
                : "Pedido creado correctamente, pero el correo no se pudo enviar.",
            notification = new
            {
                success = notificationResult.Success,
                detail = notificationResult.Message
            },
            order = order.ToApiSummary()
        });
    }

    [HttpGet("mine")]
    [Authorize(Roles = "bodega")]
    public async Task<IActionResult> Mine([FromQuery] string? estado, [FromQuery] string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var bodega = User.FindFirst("Bodega")?.Value ?? "";
        var query = _db.Orders.AsNoTracking().Include(x => x.Items).Where(x => x.Bodega == bodega);
        query = ApplyArchivo(query, archivo);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Estado == estado);
        var data = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(cancellationToken);
        return Ok(data.Select(x => x.ToApiSummary()));
    }

    [HttpGet("assigned")]
    [Authorize(Roles = "admin,supervisor,comprador")]
    public async Task<IActionResult> Assigned([FromQuery] string? bodega, [FromQuery] string? estado, [FromQuery] string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var (isAdmin, scopedBodegas) = await GetScopeAsync(cancellationToken);
        var query = _db.Orders.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (!isAdmin) query = query.Where(x => scopedBodegas.Contains(x.Bodega));
        if (!string.IsNullOrWhiteSpace(bodega)) query = query.Where(x => x.Bodega == bodega);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Estado == estado);
        query = ApplyArchivo(query, archivo);
        var data = await query.OrderByDescending(x => x.Id).Take(200).ToListAsync(cancellationToken);
        return Ok(data.Select(x => x.ToApiSummary()));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        var order = await _db.Orders.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (order == null) return NotFound(new { message = "Pedido no encontrado." });
        if (!await HasAccessAsync(order, cancellationToken)) return Forbid();
        return Ok(order.ToApiSummary());
    }

    [HttpPut("{id:int}/status")]
    [Authorize(Roles = "admin,supervisor,comprador")]
    public async Task<IActionResult> UpdateStatus(int id, ApiOrderStatusRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        if (!DbInitializer.EstadosPedido.Contains(request.Estado))
            return BadRequest(new { message = "Estado no válido." });

        var order = await _db.Orders.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (order == null) return NotFound(new { message = "Pedido no encontrado." });
        if (!await HasAccessAsync(order, cancellationToken)) return Forbid();

        order.Estado = request.Estado;
        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = User.Identity?.Name ?? "",
            Accion = "api_estado_actualizado",
            Detalle = $"Pedido #{order.Id} -> {request.Estado}"
        });
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(new { message = "Estado actualizado correctamente." });
    }

    [HttpPost("{id:int}/approve")]
    [Authorize(Roles = "admin,supervisor,comprador")]
    public async Task<IActionResult> Approve(int id, CancellationToken cancellationToken)
    {
        var order = await _db.Orders.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (order == null) return NotFound(new { message = "Pedido no encontrado." });
        if (!await HasAccessAsync(order, cancellationToken)) return Forbid();

        order.Aprobado = true;
        order.AprobadoPor = User.Identity?.Name ?? "";
        if (order.Estado == "pendiente") order.Estado = "aprobado";
        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = User.Identity?.Name ?? "",
            Accion = "api_pedido_aprobado",
            Detalle = $"Pedido #{order.Id} aprobado"
        });
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(new { message = "Pedido aprobado correctamente." });
    }

    private IQueryable<Order> ApplyArchivo(IQueryable<Order> query, string archivo)
    {
        if (archivo == "activos") return query.Where(x => !x.Archivado);
        if (archivo == "archivados") return query.Where(x => x.Archivado);
        return query;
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

    private async Task<bool> HasAccessAsync(Order order, CancellationToken cancellationToken)
    {
        if (User.IsInRole("admin")) return true;
        if (User.IsInRole("bodega")) return (User.FindFirst("Bodega")?.Value ?? "") == order.Bodega;
        var (_, scopedBodegas) = await GetScopeAsync(cancellationToken);
        return scopedBodegas.Contains(order.Bodega);
    }
}
