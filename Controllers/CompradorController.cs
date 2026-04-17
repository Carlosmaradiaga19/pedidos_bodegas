using System.Globalization;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Controllers;

[Authorize(Roles = "comprador")]
public class CompradorController : Controller
{
    private readonly AppDbContext _db;

    public CompradorController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? bodega, string? fecha, string? estado, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var currentUser = await GetCurrentUserAsync(cancellationToken);
        if (currentUser == null)
        {
            TempData["Error"] = "No se pudo identificar el comprador.";
            return RedirectToAction("Login", "Account");
        }

        var scopedBodegas = await GetScopedBodegasAsync(currentUser.Id, cancellationToken);
        var tiposPermitidos = GetAllowedOrderTypes(currentUser);
        var selectedBodega = NormalizeScopedBodegaFilter(bodega, scopedBodegas, false);

        var vm = new AdminDashboardViewModel
        {
            Bodegas = scopedBodegas,
            EstadosPedido = DbInitializer.EstadosPedido.ToList(),
            FiltroBodega = selectedBodega,
            FiltroFecha = fecha ?? "",
            FiltroEstado = estado ?? "",
            FiltroArchivo = archivo,
            CanManageCatalog = false,
            CanManageUsers = false,
            IsRestrictedToAssignments = true,
            AssignedBodegas = scopedBodegas,
            ScopeTitle = "Pedidos recibidos por comprador"
        };

        var filteredOrdersQuery = ApplyOrderFilters(
            _db.Orders.AsNoTracking().Include(x => x.Items),
            selectedBodega,
            fecha,
            estado,
            archivo,
            scopedBodegas,
            tiposPermitidos);

        var filteredOrders = await filteredOrdersQuery.OrderByDescending(x => x.Id).Take(100).ToListAsync(cancellationToken);
        vm.PedidosRecientes = filteredOrders.Select(MapOrder).ToList();

        var scopedOrders = ApplyOrderFilters(_db.Orders.AsNoTracking(), null, null, null, "todos", scopedBodegas, tiposPermitidos);
        var scopedOrderDetails = ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), null, null, null, "todos", scopedBodegas, tiposPermitidos);

        vm.TotalPedidos = await scopedOrders.CountAsync(cancellationToken);
        vm.TotalUnidades = await scopedOrderDetails.SumAsync(x => (int?)x.Cantidad, cancellationToken) ?? 0;
        vm.TotalCostoSolicitado = await scopedOrderDetails.SumAsync(x => (decimal?)(x.Cantidad * x.PrecioCosto), cancellationToken) ?? 0m;
        vm.TotalBodegasConPedidos = await scopedOrders.Where(x => x.Bodega != "").Select(x => x.Bodega).Distinct().CountAsync(cancellationToken);
        vm.TotalPendientes = await scopedOrders.CountAsync(x => !x.Archivado && x.Estado == "pendiente", cancellationToken);
        vm.TotalArchivados = await scopedOrders.CountAsync(x => x.Archivado, cancellationToken);
        vm.ResumenProductos = await BuildResumenProductos(selectedBodega, fecha, estado, archivo, scopedBodegas, tiposPermitidos, cancellationToken);
        vm.ResumenProveedores = await BuildResumenProveedores(selectedBodega, fecha, estado, archivo, scopedBodegas, tiposPermitidos, cancellationToken);
        vm.TopProductosChart = await BuildTopProductosChart(scopedBodegas, tiposPermitidos, cancellationToken);
        vm.TopBodegasChart = await BuildTopBodegasChart(scopedBodegas, tiposPermitidos, cancellationToken);
        vm.EstadosChart = await BuildEstadosChart(scopedBodegas, tiposPermitidos, cancellationToken);

        if (!tiposPermitidos.Any())
        {
            TempData["Error"] = "Este comprador no tiene tipos de pedido asignados. Configúralo desde usuarios.";
        }
        else if (!scopedBodegas.Any())
        {
            TempData["Error"] = "Este comprador no tiene bodegas asignadas todavía.";
        }

        return View("~/Views/Admin/Index.cshtml", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ActualizarEstado(int id, string estado, string? bodega, string? fecha, string? estadoFiltro, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        if (!DbInitializer.EstadosPedido.Contains(estado))
        {
            TempData["Error"] = "Estado no válido.";
            return RedirectToAction(nameof(Index), new { bodega, fecha, estado = estadoFiltro, archivo });
        }

        var pedido = await GetAccessibleOrderAsync(id, false, cancellationToken);
        if (pedido == null)
        {
            TempData["Error"] = "Pedido no encontrado o sin acceso.";
            return RedirectToAction(nameof(Index));
        }

        pedido.Estado = estado;
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index), new { bodega, fecha, estado = estadoFiltro, archivo });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Aprobar(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, false, cancellationToken);
        if (pedido == null) { TempData["Error"] = "Pedido no encontrado o sin acceso."; return RedirectToAction(nameof(Index)); }
        pedido.Aprobado = true;
        pedido.AprobadoPor = User.Identity?.Name ?? "";
        if (pedido.Estado == "pendiente") pedido.Estado = "aprobado";
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rechazar(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, false, cancellationToken);
        if (pedido == null) { TempData["Error"] = "Pedido no encontrado o sin acceso."; return RedirectToAction(nameof(Index)); }
        pedido.Aprobado = false;
        pedido.AprobadoPor = User.Identity?.Name ?? "";
        pedido.Estado = "rechazado";
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Archivar(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, false, cancellationToken);
        if (pedido == null) { TempData["Error"] = "Pedido no encontrado o sin acceso."; return RedirectToAction(nameof(Index)); }
        pedido.Archivado = true;
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Desarchivar(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, false, cancellationToken);
        if (pedido == null) { TempData["Error"] = "Pedido no encontrado o sin acceso."; return RedirectToAction(nameof(Index)); }
        pedido.Archivado = false;
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> ImprimirPedido(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, true, cancellationToken, asNoTracking: true);
        if (pedido == null) return RedirectToAction(nameof(Index));
        return View("~/Views/Admin/ImprimirPedido.cshtml", MapOrder(pedido));
    }

    [HttpGet]
    public async Task<IActionResult> ExportarResumen(string? bodega, string? fecha, string? estado, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var user = await GetCurrentUserAsync(cancellationToken);
        if (user == null) return RedirectToAction(nameof(Index));
        var scopedBodegas = await GetScopedBodegasAsync(user.Id, cancellationToken);
        var tiposPermitidos = GetAllowedOrderTypes(user);
        var resumen = await BuildResumenProductos(bodega, fecha, estado, archivo, scopedBodegas, tiposPermitidos, cancellationToken);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Resumen productos");
        ws.Cell(1, 1).Value = "Código";
        ws.Cell(1, 2).Value = "Producto";
        ws.Cell(1, 3).Value = "Proveedor";
        ws.Cell(1, 4).Value = "Costo unitario";
        ws.Cell(1, 5).Value = "Pedidos";
        ws.Cell(1, 6).Value = "Total a comprar";
        ws.Cell(1, 7).Value = "Costo total";
        var row = 2;
        foreach (var item in resumen)
        {
            ws.Cell(row, 1).Value = item.Codigo;
            ws.Cell(row, 2).Value = item.Producto;
            ws.Cell(row, 3).Value = item.Proveedor;
            ws.Cell(row, 4).Value = item.PrecioCosto;
            ws.Cell(row, 5).Value = item.TotalPedidos;
            ws.Cell(row, 6).Value = item.TotalCantidad;
            ws.Cell(row, 7).Value = item.TotalCosto;
            row++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"resumen_comprador_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ExportarPedidos(string? bodega, string? fecha, string? estado, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var user = await GetCurrentUserAsync(cancellationToken);
        if (user == null) return RedirectToAction(nameof(Index));
        var scopedBodegas = await GetScopedBodegasAsync(user.Id, cancellationToken);
        var tiposPermitidos = GetAllowedOrderTypes(user);
        var orders = await ApplyOrderFilters(_db.Orders.AsNoTracking().Include(x => x.Items), bodega, fecha, estado, archivo, scopedBodegas, tiposPermitidos)
            .OrderByDescending(x => x.Id).ToListAsync(cancellationToken);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Pedidos");
        ws.Cell(1, 1).Value = "Pedido";
        ws.Cell(1, 2).Value = "Bodega";
        ws.Cell(1, 3).Value = "Fecha";
        ws.Cell(1, 4).Value = "Estado";
        ws.Cell(1, 5).Value = "Tipo";
        ws.Cell(1, 6).Value = "Producto";
        ws.Cell(1, 7).Value = "Proveedor";
        ws.Cell(1, 8).Value = "Cantidad";
        ws.Cell(1, 9).Value = "Costo";
        var row = 2;
        foreach (var order in orders)
        {
            foreach (var item in order.Items)
            {
                ws.Cell(row, 1).Value = order.Id;
                ws.Cell(row, 2).Value = order.Bodega;
                ws.Cell(row, 3).Value = order.FechaSolicitud.ToString("yyyy-MM-dd");
                ws.Cell(row, 4).Value = order.Estado;
                ws.Cell(row, 5).Value = order.TipoPedido;
                ws.Cell(row, 6).Value = item.Producto;
                ws.Cell(row, 7).Value = item.Proveedor;
                ws.Cell(row, 8).Value = item.Cantidad;
                ws.Cell(row, 9).Value = item.PrecioCosto;
                row++;
            }
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"pedidos_comprador_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    private async Task<AppUser?> GetCurrentUserAsync(CancellationToken cancellationToken)
        => await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Username == (User.Identity!.Name ?? ""), cancellationToken);

    private static List<string> GetAllowedOrderTypes(AppUser user)
    {
        var tipos = new List<string>();
        if (user.PuedeRecibirPedidoAlmacen) tipos.Add(OrderTypes.Almacen);
        if (user.PuedeRecibirCompraDirecta) tipos.Add(OrderTypes.CompraDirecta);
        return tipos;
    }

    private async Task<List<string>> GetScopedBodegasAsync(int userId, CancellationToken cancellationToken)
        => await _db.UserBodegaAssignments.AsNoTracking().Where(x => x.UserId == userId).Select(x => x.Bodega!.Nombre).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);

    private static string NormalizeScopedBodegaFilter(string? bodega, List<string> scopedBodegas, bool isAdmin)
    {
        var selected = (bodega ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(selected)) return "";
        return isAdmin || scopedBodegas.Contains(selected) ? selected : "";
    }

    private IQueryable<Order> ApplyOrderFilters(IQueryable<Order> query, string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas, List<string>? allowedTipos)
    {
        if (allowedBodegas != null)
            query = query.Where(x => allowedBodegas.Contains(x.Bodega));
        if (allowedTipos != null)
        {
            if (!allowedTipos.Any()) query = query.Where(x => false);
            else query = query.Where(x => allowedTipos.Contains(x.TipoPedido));
        }
        if (!string.IsNullOrWhiteSpace(bodega)) query = query.Where(x => x.Bodega == bodega);
        if (!string.IsNullOrWhiteSpace(fecha) && DateTime.TryParse(fecha, out var fechaParsed)) query = query.Where(x => x.FechaSolicitud.Date == fechaParsed.Date);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Estado == estado);
        if (archivo == "activos") query = query.Where(x => !x.Archivado);
        else if (archivo == "archivados") query = query.Where(x => x.Archivado);
        return query;
    }

    private IQueryable<OrderDetail> ApplyOrderDetailsScope(IQueryable<OrderDetail> query, string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas, List<string>? allowedTipos)
    {
        var orders = ApplyOrderFilters(_db.Orders.AsNoTracking(), bodega, fecha, estado, archivo, allowedBodegas, allowedTipos).Select(x => x.Id);
        return query.Where(x => orders.Contains(x.OrderId));
    }

    private async Task<List<ResumenProductoViewModel>> BuildResumenProductos(string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas, List<string>? allowedTipos, CancellationToken cancellationToken)
        => await ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), bodega, fecha, estado, archivo, allowedBodegas, allowedTipos)
            .GroupBy(x => new { x.Codigo, x.Producto, x.Proveedor, x.PrecioCosto })
            .Select(g => new ResumenProductoViewModel
            {
                Codigo = g.Key.Codigo,
                Producto = g.Key.Producto,
                Proveedor = g.Key.Proveedor,
                PrecioCosto = g.Key.PrecioCosto,
                TotalPedidos = g.Select(x => x.OrderId).Distinct().Count(),
                TotalCantidad = g.Sum(x => x.Cantidad),
                TotalCosto = g.Sum(x => x.Cantidad * x.PrecioCosto)
            }).OrderByDescending(x => x.TotalCantidad).ToListAsync(cancellationToken);

    private async Task<List<ResumenProveedorViewModel>> BuildResumenProveedores(string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas, List<string>? allowedTipos, CancellationToken cancellationToken)
        => await ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), bodega, fecha, estado, archivo, allowedBodegas, allowedTipos)
            .GroupBy(x => x.Proveedor)
            .Select(g => new ResumenProveedorViewModel
            {
                Proveedor = g.Key,
                TotalPedidos = g.Select(x => x.OrderId).Distinct().Count(),
                TotalCantidad = g.Sum(x => x.Cantidad),
                TotalCosto = g.Sum(x => x.Cantidad * x.PrecioCosto)
            }).OrderByDescending(x => x.TotalCosto).ToListAsync(cancellationToken);

    private async Task<List<DashboardBarItem>> BuildTopProductosChart(List<string>? allowedBodegas, List<string>? allowedTipos, CancellationToken cancellationToken)
    {
        var rows = await ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), null, null, null, "activos", allowedBodegas, allowedTipos)
            .GroupBy(x => x.Producto).Select(g => new { Label = g.Key, Valor = g.Sum(x => x.Cantidad) })
            .OrderByDescending(x => x.Valor).Take(6).ToListAsync(cancellationToken);
        return BuildBars(rows.Select(x => (x.Label, x.Valor)).ToList());
    }

    private async Task<List<DashboardBarItem>> BuildTopBodegasChart(List<string>? allowedBodegas, List<string>? allowedTipos, CancellationToken cancellationToken)
    {
        var rows = await ApplyOrderFilters(_db.Orders.AsNoTracking(), null, null, null, "activos", allowedBodegas, allowedTipos)
            .GroupBy(x => x.Bodega).Select(g => new { Label = g.Key, Valor = g.Count() })
            .OrderByDescending(x => x.Valor).Take(6).ToListAsync(cancellationToken);
        return BuildBars(rows.Select(x => (x.Label, x.Valor)).ToList());
    }

    private async Task<List<DashboardBarItem>> BuildEstadosChart(List<string>? allowedBodegas, List<string>? allowedTipos, CancellationToken cancellationToken)
    {
        var rows = await ApplyOrderFilters(_db.Orders.AsNoTracking(), null, null, null, "activos", allowedBodegas, allowedTipos)
            .GroupBy(x => x.Estado).Select(g => new { Label = g.Key, Valor = g.Count() })
            .OrderByDescending(x => x.Valor).ToListAsync(cancellationToken);
        return BuildBars(rows.Select(x => (x.Label, x.Valor)).ToList());
    }

    private static List<DashboardBarItem> BuildBars(List<(string label, int valor)> rows)
    {
        var max = rows.Any() ? rows.Max(x => x.valor) : 0;
        return rows.Select(x => new DashboardBarItem { Label = x.label, Valor = x.valor, Porcentaje = max == 0 ? 0 : (int)Math.Round((x.valor * 100.0) / max) }).ToList();
    }

    private async Task<Order?> GetAccessibleOrderAsync(int id, bool includeItems, CancellationToken cancellationToken, bool asNoTracking = false)
    {
        var user = await GetCurrentUserAsync(cancellationToken);
        if (user == null) return null;
        var scopedBodegas = await GetScopedBodegasAsync(user.Id, cancellationToken);
        var tiposPermitidos = GetAllowedOrderTypes(user);

        IQueryable<Order> query = _db.Orders;
        if (asNoTracking) query = query.AsNoTracking();
        if (includeItems) query = query.Include(x => x.Items);
        query = query.Where(x => x.Id == id);
        if (scopedBodegas.Any()) query = query.Where(x => scopedBodegas.Contains(x.Bodega)); else query = query.Where(x => false);
        if (tiposPermitidos.Any()) query = query.Where(x => tiposPermitidos.Contains(x.TipoPedido)); else query = query.Where(x => false);
        return await query.FirstOrDefaultAsync(cancellationToken);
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
        Items = x.Items.OrderBy(i => string.IsNullOrWhiteSpace(i.Producto) ? i.ProductId.ToString() : i.Producto).Select(i => new OrderItemDisplayViewModel
        {
            Codigo = i.Codigo,
            Producto = i.Producto,
            Proveedor = i.Proveedor,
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
