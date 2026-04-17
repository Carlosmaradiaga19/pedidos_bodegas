using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;
using PedidosBodegasNetFull.Services;

namespace PedidosBodegasNetFull.Controllers;

[Authorize(Roles = "bodega")]
public class BodegaController : Controller
{
    private readonly AppDbContext _db;
    private readonly IOrderNotificationDispatcher _notificationDispatcher;
    private readonly IActiveCatalogService _catalogService;

    public BodegaController(
        AppDbContext db,
        IOrderNotificationDispatcher notificationDispatcher,
        IActiveCatalogService catalogService)
    {
        _db = db;
        _notificationDispatcher = notificationDispatcher;
        _catalogService = catalogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new CreateOrderViewModel
        {
            Bodega = User.FindFirst("Bodega")?.Value ?? "",
            Fecha = DateTime.Today,
            Prioridad = "media",
            TipoPedido = OrderTypes.Almacen,
            Productos = await _catalogService.GetProductosActivosAsync(cancellationToken)
        };
        ViewBag.Prioridades = DbInitializer.Prioridades;
        ViewBag.TiposPedido = DbInitializer.TiposPedido;
        return View(model);
    }


    [HttpGet]
    public async Task<IActionResult> Editar(int id, CancellationToken cancellationToken)
    {
        var bodegaUsuario = User.FindFirst("Bodega")?.Value ?? "";
        var username = User.Identity?.Name ?? "";

        var pedido = await _db.Orders
            .AsNoTracking()
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == id && x.Bodega == bodegaUsuario && x.CreadoPorUsername == username && x.Estado == "rechazado", cancellationToken);

        if (pedido == null)
        {
            TempData["Error"] = "Solo puedes modificar pedidos rechazados creados por tu usuario.";
            return RedirectToAction(nameof(MisPedidos));
        }

        var productos = await _catalogService.GetProductosActivosAsync(cancellationToken);
        var cantidades = pedido.Items.GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.Sum(i => i.Cantidad));
        foreach (var producto in productos)
        {
            if (cantidades.TryGetValue(producto.ProductId, out var cantidad))
            {
                producto.Cantidad = cantidad;
            }
        }

        var model = new CreateOrderViewModel
        {
            OrderId = pedido.Id,
            EsEdicion = true,
            Bodega = pedido.Bodega,
            Fecha = pedido.FechaSolicitud == default ? DateTime.Today : pedido.FechaSolicitud.Date,
            Prioridad = string.IsNullOrWhiteSpace(pedido.Prioridad) ? "media" : pedido.Prioridad,
            TipoPedido = string.IsNullOrWhiteSpace(pedido.TipoPedido) ? OrderTypes.Almacen : pedido.TipoPedido,
            FechaEntregaEstimada = pedido.FechaEntregaEstimada,
            Observaciones = pedido.Observaciones ?? "",
            Productos = productos
        };

        ViewBag.Prioridades = DbInitializer.Prioridades;
        ViewBag.TiposPedido = DbInitializer.TiposPedido;
        return View("Index", model);
    }

    [HttpPost]
    [EnableRateLimiting("order-post")]
    [RequestFormLimits(ValueCountLimit = 10000)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Crear(CreateOrderViewModel model, CancellationToken cancellationToken)
    {
        ViewBag.Prioridades = DbInitializer.Prioridades;
        ViewBag.TiposPedido = DbInitializer.TiposPedido;

        try
        {
            var bodegaUsuario = User.FindFirst("Bodega")?.Value ?? "";
            if (string.IsNullOrWhiteSpace(bodegaUsuario))
            {
                TempData["Error"] = "No se pudo identificar la bodega del usuario.";
                return RedirectToAction(nameof(Index));
            }

            var bodegaActiva = await _db.Bodegas.AsNoTracking().AnyAsync(x => x.Activa && x.Nombre == bodegaUsuario, cancellationToken);
            if (!bodegaActiva)
            {
                TempData["Error"] = "La bodega asignada al usuario está inactiva o no existe.";
                return RedirectToAction(nameof(Index));
            }

            var productosFormulario = model.Productos ?? new List<ProductQuantityInput>();
            var seleccionados = productosFormulario
                .Where(x => x.ProductId > 0 && (x.Cantidad ?? 0) > 0)
                .GroupBy(x => x.ProductId)
                .Select(g => new { ProductId = g.Key, Cantidad = g.Sum(x => x.Cantidad ?? 0) })
                .ToList();

            if (seleccionados.Count == 0)
            {
                TempData["Error"] = "Debes colocar cantidad al menos a un producto para enviar el pedido.";
                return RedirectToAction(nameof(Index));
            }

            var ids = seleccionados.Select(x => x.ProductId).Distinct().ToList();
            var productosDb = await _db.Products
                .Where(x => ids.Contains(x.Id) && x.Estado == ProductStates.Activo)
                .ToDictionaryAsync(x => x.Id, cancellationToken);

            if (productosDb.Count == 0)
            {
                TempData["Error"] = "No hay productos activos válidos para procesar el pedido.";
                return RedirectToAction(nameof(Index));
            }

            var prioridad = string.IsNullOrWhiteSpace(model.Prioridad) || !DbInitializer.Prioridades.Contains(model.Prioridad)
                ? "media"
                : model.Prioridad;

            var tipoPedido = string.IsNullOrWhiteSpace(model.TipoPedido) || !DbInitializer.TiposPedido.Contains(model.TipoPedido)
                ? OrderTypes.Almacen
                : model.TipoPedido;

            var usernameActual = User.Identity?.Name ?? "";
            var esEdicion = model.EsEdicion && model.OrderId.HasValue;
            Order pedido;
            if (esEdicion)
            {
                pedido = await _db.Orders
                    .Include(x => x.Items)
                    .FirstOrDefaultAsync(x => x.Id == model.OrderId!.Value && x.Bodega == bodegaUsuario && x.CreadoPorUsername == usernameActual && x.Estado == "rechazado", cancellationToken)
                    ?? throw new InvalidOperationException("El pedido rechazado ya no está disponible para edición.");

                pedido.FechaSolicitud = model.Fecha == default ? DateTime.Today : model.Fecha.Date;
                pedido.CreadoEn = DateTime.Now;
                pedido.Estado = "pendiente";
                pedido.Observaciones = (model.Observaciones ?? "").Trim();
                pedido.Prioridad = prioridad;
                pedido.TipoPedido = tipoPedido;
                pedido.FechaEntregaEstimada = model.FechaEntregaEstimada;
                pedido.Aprobado = false;
                pedido.AprobadoPor = "";
                pedido.Archivado = false;
                _db.OrderDetails.RemoveRange(pedido.Items);
                pedido.Items.Clear();
            }
            else
            {
                pedido = new Order
                {
                    Bodega = bodegaUsuario,
                    FechaSolicitud = model.Fecha == default ? DateTime.Today : model.Fecha.Date,
                    CreadoEn = DateTime.Now,
                    Estado = "pendiente",
                    Observaciones = (model.Observaciones ?? "").Trim(),
                    Prioridad = prioridad,
                    TipoPedido = tipoPedido,
                    FechaEntregaEstimada = model.FechaEntregaEstimada,
                    Aprobado = false,
                    AprobadoPor = "",
                    CreadoPorUsername = usernameActual
                };
            }

            var agregados = 0;
            foreach (var item in seleccionados)
            {
                if (!productosDb.TryGetValue(item.ProductId, out var producto))
                    continue;

                pedido.Items.Add(new OrderDetail
                {
                    ProductId = producto.Id,
                    Codigo = producto.Codigo ?? "",
                    Producto = producto.Producto ?? "",
                    Proveedor = producto.Proveedor ?? "",
                    PrecioCosto = producto.PrecioCosto,
                    Cantidad = item.Cantidad
                });
                agregados++;
            }

            if (agregados == 0)
            {
                TempData["Error"] = "No se pudo construir el pedido con los productos seleccionados.";
                return RedirectToAction(nameof(Index));
            }

            if (!esEdicion)
            {
                _db.Orders.Add(pedido);
            }
            await _db.SaveChangesAsync(cancellationToken);

            _db.Bitacora.Add(new BitacoraEntry
            {
                Fecha = DateTime.Now,
                Usuario = pedido.CreadoPorUsername,
                Accion = esEdicion ? "pedido_modificado" : "pedido_creado",
                Detalle = esEdicion
                    ? $"Pedido #{pedido.Id} modificado y reenviado por {bodegaUsuario} con {agregados} líneas."
                    : $"Pedido #{pedido.Id} enviado por {bodegaUsuario} con {agregados} líneas."
            });
            await _db.SaveChangesAsync(cancellationToken);

            var username = User.Identity?.Name ?? "";
            var bodegaEmail = await _db.Users
                .AsNoTracking()
                .Where(x => x.Username == username)
                .Select(x => x.Email)
                .FirstOrDefaultAsync(cancellationToken) ?? "";

            var notificationResult = await _notificationDispatcher.NotifyOrderReceivedAsync(pedido.Id, bodegaEmail, cancellationToken);

            if (notificationResult.Success)
            {
                TempData["Success"] = esEdicion
                    ? $"Pedido modificado y reenviado correctamente con {agregados} producto(s). El correo fue enviado."
                    : $"Pedido enviado correctamente con {agregados} producto(s). El correo fue enviado.";
            }
            else
            {
                TempData["Success"] = esEdicion
                    ? $"Pedido modificado y reenviado correctamente con {agregados} producto(s)."
                    : $"Pedido enviado correctamente con {agregados} producto(s).";
                TempData["Warning"] = "El pedido se guardó, pero el correo no se pudo enviar: " + notificationResult.Message;
            }
            return RedirectToAction(nameof(MisPedidos));
        }
        catch (Exception ex)
        {
            TempData["Error"] = "Error al procesar el pedido. Detalle: " + ex.GetBaseException().Message;
            return RedirectToAction(nameof(Index));
        }
    }

    [HttpGet]
    public async Task<IActionResult> MisPedidos(string? fecha, string? estado, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var bodega = User.FindFirst("Bodega")?.Value ?? "";
        var query = _db.Orders
            .AsNoTracking()
            .Include(x => x.Items)
            .Where(x => x.Bodega == bodega);

        if (!string.IsNullOrWhiteSpace(fecha) && DateTime.TryParse(fecha, out var fechaParsed))
            query = query.Where(x => x.FechaSolicitud.Date == fechaParsed.Date);
        if (!string.IsNullOrWhiteSpace(estado))
            query = query.Where(x => x.Estado == estado);
        if (archivo == "activos")
            query = query.Where(x => !x.Archivado);
        else if (archivo == "archivados")
            query = query.Where(x => x.Archivado);

        var list = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(cancellationToken);
        ViewBag.FiltroFecha = fecha ?? "";
        ViewBag.FiltroEstado = estado ?? "";
        ViewBag.FiltroArchivo = archivo;
        ViewBag.EstadosPedido = DbInitializer.EstadosPedido;
        ViewBag.EstadosArchivo = new[] { "activos", "archivados", "todos" };
        ViewBag.TiposPedido = DbInitializer.TiposPedido;
        return View(list.Select(MapOrder).ToList());
    }

    private static OrderDisplayViewModel MapOrder(Order x) => new()
    {
        Id = x.Id,
        Bodega = x.Bodega,
        FechaSolicitud = x.FechaSolicitud,
        CreadoEn = x.CreadoEn,
        Estado = x.Estado,
        Observaciones = x.Observaciones,
        Archivado = x.Archivado,
        Prioridad = x.Prioridad,
        TipoPedido = string.IsNullOrWhiteSpace(x.TipoPedido) ? OrderTypes.Almacen : x.TipoPedido,
        FechaEntregaEstimada = x.FechaEntregaEstimada,
        Aprobado = x.Aprobado,
        AprobadoPor = x.AprobadoPor,
        CreadoPorUsername = x.CreadoPorUsername,
        Items = x.Items
            .OrderBy(i => string.IsNullOrWhiteSpace(i.Producto) ? i.ProductId.ToString() : i.Producto)
            .Select(i => new OrderItemDisplayViewModel
            {
                Codigo = string.IsNullOrWhiteSpace(i.Codigo) ? "SIN-CODIGO" : i.Codigo,
                Producto = string.IsNullOrWhiteSpace(i.Producto) ? "Producto no disponible" : i.Producto,
                Proveedor = string.IsNullOrWhiteSpace(i.Proveedor) ? "Sin proveedor" : i.Proveedor,
                PrecioCosto = i.PrecioCosto,
                Cantidad = i.Cantidad
            }).ToList(),
        TotalesPorProveedor = x.Items
            .GroupBy(i => string.IsNullOrWhiteSpace(i.Proveedor) ? "Sin proveedor" : i.Proveedor)
            .Select(g => new ProviderTotalViewModel
            {
                Proveedor = g.Key,
                TotalCantidad = g.Sum(i => i.Cantidad),
                TotalCosto = g.Sum(i => i.Cantidad * i.PrecioCosto)
            })
            .OrderByDescending(g => g.TotalCosto)
            .ToList()
    };
}
