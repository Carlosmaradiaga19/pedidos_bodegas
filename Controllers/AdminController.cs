using System.Globalization;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;
using PedidosBodegasNetFull.Services;

namespace PedidosBodegasNetFull.Controllers;

[Authorize(Roles = "admin,supervisor")]
public class AdminController : Controller
{
    private readonly AppDbContext _db;
    private readonly IActiveCatalogService _catalogService;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public AdminController(AppDbContext db, IActiveCatalogService catalogService)
    {
        _db = db;
        _catalogService = catalogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? bodega, string? fecha, string? estado, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var isAdmin = User.IsInRole("admin");
        var isRestricted = User.IsInRole("supervisor") || User.IsInRole("comprador");
        var roleLabel = User.IsInRole("comprador") ? "comprador" : (User.IsInRole("supervisor") ? "supervisor" : "admin");
        var scopedBodegas = await GetScopedBodegasAsync(cancellationToken);
        var selectedBodega = NormalizeScopedBodegaFilter(bodega, scopedBodegas, isAdmin);

        var vm = new AdminDashboardViewModel
        {
            Bodegas = scopedBodegas,
            EstadosPedido = DbInitializer.EstadosPedido.ToList(),
            FiltroBodega = selectedBodega,
            FiltroFecha = fecha ?? "",
            FiltroEstado = estado ?? "",
            FiltroArchivo = archivo,
            NuevoProducto = new ProductAdminViewModel { Estado = ProductStates.Activo },
            CanManageCatalog = isAdmin,
            CanManageUsers = isAdmin,
            IsRestrictedToAssignments = isRestricted,
            AssignedBodegas = isRestricted ? scopedBodegas : new List<string>(),
            ScopeTitle = isAdmin ? "Dashboard administrativo" : $"Pedidos asignados a {roleLabel}"
        };

        if (isAdmin)
        {
            var productos = await _db.Products.AsNoTracking().OrderBy(x => x.Producto).ToListAsync(cancellationToken);
            vm.Productos = productos.Select(MapProduct).ToList();
            vm.TotalProductos = productos.Count;
            vm.TotalProductosActivos = productos.Count(x => x.Estado == ProductStates.Activo);
            vm.TotalProductosInactivos = productos.Count(x => x.Estado == ProductStates.Inactivo);
            vm.TotalProductosBloqueados = productos.Count(x => x.Estado == ProductStates.Bloqueado);
        }

        var filteredOrdersQuery = ApplyOrderFilters(
            _db.Orders.AsNoTracking().Include(x => x.Items),
            selectedBodega,
            fecha,
            estado,
            archivo,
            isAdmin ? null : scopedBodegas);

        var filteredOrders = await filteredOrdersQuery.OrderByDescending(x => x.Id).Take(100).ToListAsync(cancellationToken);
        vm.PedidosRecientes = filteredOrders.Select(MapOrder).ToList();

        var scopedOrders = ApplyOrderFilters(_db.Orders.AsNoTracking(), null, null, null, "todos", isAdmin ? null : scopedBodegas);
        var scopedOrderDetails = ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), null, null, null, "todos", isAdmin ? null : scopedBodegas);

        vm.TotalPedidos = await scopedOrders.CountAsync(cancellationToken);
        vm.TotalUnidades = await scopedOrderDetails.SumAsync(x => (int?)x.Cantidad, cancellationToken) ?? 0;
        vm.TotalCostoSolicitado = await scopedOrderDetails.SumAsync(x => (decimal?)(x.Cantidad * x.PrecioCosto), cancellationToken) ?? 0m;
        vm.TotalBodegasConPedidos = await scopedOrders.Where(x => x.Bodega != "").Select(x => x.Bodega).Distinct().CountAsync(cancellationToken);
        vm.TotalPendientes = await scopedOrders.CountAsync(x => !x.Archivado && x.Estado == "pendiente", cancellationToken);
        vm.TotalArchivados = await scopedOrders.CountAsync(x => x.Archivado, cancellationToken);

        vm.ResumenProductos = await BuildResumenProductos(selectedBodega, fecha, estado, archivo, isAdmin ? null : scopedBodegas, cancellationToken);
        vm.ResumenProveedores = await BuildResumenProveedores(selectedBodega, fecha, estado, archivo, isAdmin ? null : scopedBodegas, cancellationToken);
        vm.Bitacora = await _db.Bitacora.AsNoTracking().OrderByDescending(x => x.Id).Take(12).ToListAsync(cancellationToken);
        vm.TopProductosChart = await BuildTopProductosChart(isAdmin ? null : scopedBodegas, cancellationToken);
        vm.TopBodegasChart = await BuildTopBodegasChart(isAdmin ? null : scopedBodegas, cancellationToken);
        vm.EstadosChart = await BuildEstadosChart(isAdmin ? null : scopedBodegas, cancellationToken);

        if (isRestricted && !scopedBodegas.Any())
        {
            TempData["Error"] = "No tienes bodegas asignadas todavía. Pide a un administrador que te las asigne.";
        }

        return View(vm);
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [EnableRateLimiting("imports")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportarCatalogo(IFormFile archivo, CancellationToken cancellationToken)
    {
        if (archivo == null || archivo.Length == 0 || !archivo.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Seleccione un archivo Excel .xlsx válido.";
            return RedirectToAction(nameof(Index));
        }

        using var stream = archivo.OpenReadStream();
        using var workbook = new XLWorkbook(stream);
        var ws = workbook.Worksheet(1);
        var used = ws.RangeUsed();
        if (used == null)
        {
            TempData["Error"] = "El archivo Excel está vacío.";
            return RedirectToAction(nameof(Index));
        }

        var headers = used.FirstRow().Cells().Select(c => c.GetString().Trim().ToLower()).ToList();
        if (!headers.Contains("codigo") || !headers.Contains("producto") || !headers.Contains("proveedor"))
        {
            TempData["Error"] = "El Excel debe tener las columnas: codigo, producto, proveedor.";
            return RedirectToAction(nameof(Index));
        }

        int colCodigo = headers.IndexOf("codigo") + 1;
        int colProducto = headers.IndexOf("producto") + 1;
        int colProveedor = headers.IndexOf("proveedor") + 1;
        int colEstado = headers.Contains("estado") ? headers.IndexOf("estado") + 1 : -1;
        int colPrecioCosto = headers.Contains("precio_costo") ? headers.IndexOf("precio_costo") + 1
            : headers.Contains("precio de costo") ? headers.IndexOf("precio de costo") + 1
            : headers.Contains("preciocosto") ? headers.IndexOf("preciocosto") + 1
            : headers.Contains("costo") ? headers.IndexOf("costo") + 1
            : -1;

        var existing = await _db.Products.ToDictionaryAsync(x => x.Codigo, StringComparer.OrdinalIgnoreCase, cancellationToken);
        foreach (var row in used.RowsUsed().Skip(1))
        {
            var codigo = row.Cell(colCodigo).GetString().Trim();
            var producto = row.Cell(colProducto).GetString().Trim();
            var proveedor = row.Cell(colProveedor).GetString().Trim();
            var estado = colEstado > 0 ? NormalizeProductState(row.Cell(colEstado).GetString()) : ProductStates.Activo;
            var precioCosto = colPrecioCosto > 0 ? ParseCostoCell(row.Cell(colPrecioCosto)) : 0m;

            if (string.IsNullOrWhiteSpace(codigo) || string.IsNullOrWhiteSpace(producto) || string.IsNullOrWhiteSpace(proveedor))
                continue;

            if (!existing.TryGetValue(codigo, out var entity))
            {
                entity = new Product { Codigo = codigo };
                existing[codigo] = entity;
                _db.Products.Add(entity);
            }

            entity.Producto = producto;
            entity.Proveedor = proveedor;
            entity.Estado = estado;
            entity.PrecioCosto = precioCosto;
        }

        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateProducts();
        TempData["Success"] = "Catálogo importado correctamente.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearProducto(ProductAdminViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Completa código, producto, proveedor y estado.";
            return RedirectToAction(nameof(Index));
        }

        var codigo = model.Codigo.Trim();
        if (await _db.Products.AnyAsync(x => x.Codigo.ToLower() == codigo.ToLower(), cancellationToken))
        {
            TempData["Error"] = "Ya existe un producto con ese código.";
            return RedirectToAction(nameof(Index));
        }

        _db.Products.Add(new Product
        {
            Codigo = codigo,
            Producto = model.Producto.Trim(),
            Proveedor = model.Proveedor.Trim(),
            PrecioCosto = model.PrecioCosto,
            Estado = NormalizeProductState(model.Estado)
        });
        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateProducts();
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarProducto(ProductAdminViewModel model, CancellationToken cancellationToken)
    {
        var producto = await _db.Products.FindAsync([model.Id], cancellationToken);
        if (producto == null)
        {
            TempData["Error"] = "Producto no encontrado.";
            return RedirectToAction(nameof(Index));
        }

        var codigo = model.Codigo.Trim();
        if (await _db.Products.AnyAsync(x => x.Id != model.Id && x.Codigo.ToLower() == codigo.ToLower(), cancellationToken))
        {
            TempData["Error"] = "Ya existe otro producto con ese código.";
            return RedirectToAction(nameof(Index));
        }

        producto.Codigo = codigo;
        producto.Producto = model.Producto.Trim();
        producto.Proveedor = model.Proveedor.Trim();
        producto.PrecioCosto = model.PrecioCosto;
        producto.Estado = NormalizeProductState(model.Estado);
        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateProducts();
        return RedirectToAction(nameof(Index));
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EliminarPedido(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, true, cancellationToken);
        if (pedido == null) { TempData["Error"] = "Pedido no encontrado o sin acceso."; return RedirectToAction(nameof(Index)); }
        _db.Orders.Remove(pedido);
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> ImprimirPedido(int id, CancellationToken cancellationToken)
    {
        var pedido = await GetAccessibleOrderAsync(id, true, cancellationToken, asNoTracking: true);
        if (pedido == null) return RedirectToAction(nameof(Index));
        return View(MapOrder(pedido));
    }

    [HttpGet]
    [Authorize(Roles = "admin")]
    public async Task<IActionResult> Usuarios(CancellationToken cancellationToken)
    {
        var bodegaOpciones = await _db.Bodegas.AsNoTracking().OrderBy(x => x.Nombre).Select(x => new BodegaOptionViewModel
        {
            Id = x.Id,
            Nombre = x.Nombre,
            Activa = x.Activa
        }).ToListAsync(cancellationToken);

        var users = await _db.Users
            .AsNoTracking()
            .Include(x => x.BodegasAsignadas)
                .ThenInclude(x => x.Bodega)
            .OrderByDescending(x => x.Rol)
            .ThenBy(x => x.Nombre)
            .ToListAsync(cancellationToken);

        var vm = new UsersPageViewModel
        {
            Bodegas = await _catalogService.GetBodegasActivasAsync(cancellationToken),
            BodegaOpciones = bodegaOpciones,
            CatalogoBodegas = bodegaOpciones.Select(x => new BodegaAdminViewModel { Id = x.Id, Nombre = x.Nombre, Activa = x.Activa }).ToList(),
            Usuarios = users.Select(x => new UserEditViewModel
            {
                Id = x.Id,
                Username = x.Username,
                Nombre = x.Nombre,
                Rol = x.Rol,
                Bodega = x.Bodega,
                Email = x.Email,
                Password = "",
                PuedeRecibirPedidoAlmacen = x.PuedeRecibirPedidoAlmacen,
                PuedeRecibirCompraDirecta = x.PuedeRecibirCompraDirecta,
                AssignedBodegaIds = x.BodegasAsignadas.Select(a => a.BodegaId).ToList(),
                AssignedBodegaNombres = x.BodegasAsignadas.Where(a => a.Bodega != null).Select(a => a.Bodega!.Nombre).OrderBy(n => n).ToList()
            }).ToList()
        };
        return View(vm);
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearUsuario(UserEditViewModel model, CancellationToken cancellationToken)
    {
        var role = NormalizeRole(model.Rol);
        if (!ModelState.IsValid) { TempData["Error"] = "Completa los campos del nuevo usuario."; return RedirectToAction(nameof(Usuarios)); }
        if (await _db.Users.AnyAsync(x => x.Username.ToLower() == model.Username.ToLower(), cancellationToken)) { TempData["Error"] = "Ese usuario ya existe."; return RedirectToAction(nameof(Usuarios)); }
        if (model.Password.Length < 8) { TempData["Error"] = "La contraseña debe tener al menos 8 caracteres."; return RedirectToAction(nameof(Usuarios)); }
        if (role == "bodega" && !await BodegaExisteActivaAsync(model.Bodega, cancellationToken)) { TempData["Error"] = "Debes asignar una bodega activa válida."; return RedirectToAction(nameof(Usuarios)); }
        if (role == "comprador" && !model.PuedeRecibirPedidoAlmacen && !model.PuedeRecibirCompraDirecta) { TempData["Error"] = "Al comprador debes asignarle al menos un tipo de pedido: almacén, compra directa o ambos."; return RedirectToAction(nameof(Usuarios)); }

        var user = new AppUser { Username = model.Username.Trim(), Nombre = model.Nombre.Trim(), Rol = role, Bodega = role == "bodega" ? (model.Bodega ?? "") : "", Email = (model.Email ?? "").Trim(), ForcePasswordChange = true, PuedeRecibirPedidoAlmacen = role == "comprador" && model.PuedeRecibirPedidoAlmacen, PuedeRecibirCompraDirecta = role == "comprador" && model.PuedeRecibirCompraDirecta };
        user.PasswordHash = _hasher.HashPassword(user, model.Password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync(cancellationToken);
        await SyncUserAssignmentsAsync(user, model.AssignedBodegaIds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarUsuario(UserEditViewModel model, CancellationToken cancellationToken)
    {
        var user = await _db.Users.Include(x => x.BodegasAsignadas).FirstOrDefaultAsync(x => x.Id == model.Id, cancellationToken);
        if (user == null) { TempData["Error"] = "Usuario no encontrado."; return RedirectToAction(nameof(Usuarios)); }

        var role = NormalizeRole(model.Rol);
        if (user.Username == "admin" && role != "admin") { TempData["Error"] = "El admin principal debe seguir siendo admin."; return RedirectToAction(nameof(Usuarios)); }
        if (role == "bodega" && !await BodegaExisteActivaAsync(model.Bodega, cancellationToken)) { TempData["Error"] = "Debes asignar una bodega activa válida."; return RedirectToAction(nameof(Usuarios)); }
        if (role == "comprador" && !model.PuedeRecibirPedidoAlmacen && !model.PuedeRecibirCompraDirecta) { TempData["Error"] = "Al comprador debes asignarle al menos un tipo de pedido: almacén, compra directa o ambos."; return RedirectToAction(nameof(Usuarios)); }

        user.Nombre = model.Nombre.Trim();
        user.Rol = role;
        user.Bodega = role == "bodega" ? (model.Bodega ?? "") : "";
        user.Email = (model.Email ?? "").Trim();
        user.PuedeRecibirPedidoAlmacen = role == "comprador" && model.PuedeRecibirPedidoAlmacen;
        user.PuedeRecibirCompraDirecta = role == "comprador" && model.PuedeRecibirCompraDirecta;
        if (!string.IsNullOrWhiteSpace(model.Password))
        {
            if (model.Password.Length < 8) { TempData["Error"] = "La nueva contraseña debe tener al menos 8 caracteres."; return RedirectToAction(nameof(Usuarios)); }
            user.PasswordHash = _hasher.HashPassword(user, model.Password);
            user.ForcePasswordChange = true;
        }
        await SyncUserAssignmentsAsync(user, model.AssignedBodegaIds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(int id, string nuevaPassword, CancellationToken cancellationToken)
    {
        var user = await _db.Users.FindAsync([id], cancellationToken);
        if (user == null) { TempData["Error"] = "Usuario no encontrado."; return RedirectToAction(nameof(Usuarios)); }
        if (string.IsNullOrWhiteSpace(nuevaPassword) || nuevaPassword.Length < 8) { TempData["Error"] = "La nueva contraseña debe tener al menos 8 caracteres."; return RedirectToAction(nameof(Usuarios)); }
        user.PasswordHash = _hasher.HashPassword(user, nuevaPassword);
        user.FailedAttempts = 0;
        user.LockedUntil = null;
        user.ForcePasswordChange = true;
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EliminarUsuario(int id, CancellationToken cancellationToken)
    {
        var user = await _db.Users.Include(x => x.BodegasAsignadas).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (user == null) { TempData["Error"] = "Usuario no encontrado."; return RedirectToAction(nameof(Usuarios)); }
        if (user.Username == "admin") { TempData["Error"] = "El usuario admin principal no se puede eliminar."; return RedirectToAction(nameof(Usuarios)); }
        _db.Users.Remove(user);
        await _db.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CrearBodega(BodegaAdminViewModel model, CancellationToken cancellationToken)
    {
        var nombre = (model.Nombre ?? "").Trim();
        if (string.IsNullOrWhiteSpace(nombre))
        {
            TempData["Error"] = "Escribe el nombre de la bodega.";
            return RedirectToAction(nameof(Usuarios));
        }

        if (await _db.Bodegas.AnyAsync(x => x.Nombre.ToLower() == nombre.ToLower(), cancellationToken))
        {
            TempData["Error"] = "Ya existe una bodega con ese nombre.";
            return RedirectToAction(nameof(Usuarios));
        }

        _db.Bodegas.Add(new BodegaConfig { Nombre = nombre, Activa = true });
        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateBodegas();
        TempData["Success"] = "Bodega creada correctamente.";
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditarBodega(BodegaAdminViewModel model, CancellationToken cancellationToken)
    {
        var bodega = await _db.Bodegas.FindAsync([model.Id], cancellationToken);
        if (bodega == null)
        {
            TempData["Error"] = "Bodega no encontrada.";
            return RedirectToAction(nameof(Usuarios));
        }

        var nombreNuevo = (model.Nombre ?? "").Trim();
        if (string.IsNullOrWhiteSpace(nombreNuevo))
        {
            TempData["Error"] = "El nombre de la bodega es obligatorio.";
            return RedirectToAction(nameof(Usuarios));
        }

        if (await _db.Bodegas.AnyAsync(x => x.Id != model.Id && x.Nombre.ToLower() == nombreNuevo.ToLower(), cancellationToken))
        {
            TempData["Error"] = "Ya existe otra bodega con ese nombre.";
            return RedirectToAction(nameof(Usuarios));
        }

        var nombreAnterior = bodega.Nombre;
        bodega.Nombre = nombreNuevo;
        bodega.Activa = model.Activa;

        if (!string.Equals(nombreAnterior, nombreNuevo, StringComparison.Ordinal))
        {
            var usuarios = await _db.Users.Where(x => x.Bodega == nombreAnterior).ToListAsync(cancellationToken);
            foreach (var usuario in usuarios)
            {
                usuario.Bodega = nombreNuevo;
            }

            var pedidos = await _db.Orders.Where(x => x.Bodega == nombreAnterior).ToListAsync(cancellationToken);
            foreach (var pedido in pedidos)
            {
                pedido.Bodega = nombreNuevo;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateBodegas();
        TempData["Success"] = "Bodega actualizada correctamente.";
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CambiarEstadoBodega(int id, bool activa, CancellationToken cancellationToken)
    {
        var bodega = await _db.Bodegas.FindAsync([id], cancellationToken);
        if (bodega == null)
        {
            TempData["Error"] = "Bodega no encontrada.";
            return RedirectToAction(nameof(Usuarios));
        }

        bodega.Activa = activa;
        await _db.SaveChangesAsync(cancellationToken);
        _catalogService.InvalidateBodegas();
        TempData["Success"] = activa ? "Bodega activada." : "Bodega inactivada.";
        return RedirectToAction(nameof(Usuarios));
    }

    [HttpGet]
    public async Task<IActionResult> ExportarResumen(string? bodega, string? fecha, string? estado, string archivo = "activos", CancellationToken cancellationToken = default)
    {
        var resumen = await BuildResumenProductos(bodega, fecha, estado, archivo, User.IsInRole("admin") ? null : await GetScopedBodegasAsync(cancellationToken), cancellationToken);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Resumen productos");
        ws.Cell(1, 1).Value = "Código";
        ws.Cell(1, 2).Value = "Producto";
        ws.Cell(1, 3).Value = "Proveedor";
        ws.Cell(1, 4).Value = "Costo unitario";
        ws.Cell(1, 5).Value = "Pedidos";
        ws.Cell(1, 6).Value = "Total a comprar";
        ws.Cell(1, 7).Value = "Costo total";
        for (int i = 0; i < resumen.Count; i++)
        {
            var r = resumen[i];
            ws.Cell(i + 2, 1).Value = r.Codigo;
            ws.Cell(i + 2, 2).Value = r.Producto;
            ws.Cell(i + 2, 3).Value = r.Proveedor;
            ws.Cell(i + 2, 4).Value = r.PrecioCosto;
            ws.Cell(i + 2, 5).Value = r.TotalPedidos;
            ws.Cell(i + 2, 6).Value = r.TotalCantidad;
            ws.Cell(i + 2, 7).Value = r.TotalCosto;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "resumen_productos.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ExportarPedidos(string? bodega, string? fecha, CancellationToken cancellationToken = default)
    {
        var query = ApplyOrderFilters(
            _db.Orders.AsNoTracking().Include(x => x.Items),
            bodega,
            fecha,
            null,
            "todos",
            User.IsInRole("admin") ? null : await GetScopedBodegasAsync(cancellationToken));

        var pedidos = await query.OrderByDescending(x => x.Id).ToListAsync(cancellationToken);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Pedidos");
        ws.Cell(1, 1).Value = "PedidoId";
        ws.Cell(1, 2).Value = "Bodega";
        ws.Cell(1, 3).Value = "Fecha";
        ws.Cell(1, 4).Value = "Estado";
        ws.Cell(1, 5).Value = "Código";
        ws.Cell(1, 6).Value = "Producto";
        ws.Cell(1, 7).Value = "Proveedor";
        ws.Cell(1, 8).Value = "Cantidad";
        ws.Cell(1, 9).Value = "Costo unitario";
        ws.Cell(1, 10).Value = "Subtotal costo";
        int row = 2;
        foreach (var pedido in pedidos)
        foreach (var item in pedido.Items.OrderBy(i => string.IsNullOrWhiteSpace(i.Producto) ? i.ProductId.ToString() : i.Producto))
        {
            ws.Cell(row, 1).Value = pedido.Id;
            ws.Cell(row, 2).Value = pedido.Bodega;
            ws.Cell(row, 3).Value = pedido.FechaSolicitud.ToString("yyyy-MM-dd");
            ws.Cell(row, 4).Value = pedido.Estado;
            ws.Cell(row, 5).Value = item.Codigo;
            ws.Cell(row, 6).Value = item.Producto;
            ws.Cell(row, 7).Value = item.Proveedor;
            ws.Cell(row, 8).Value = item.Cantidad;
            ws.Cell(row, 9).Value = item.PrecioCosto;
            ws.Cell(row, 10).Value = item.Cantidad * item.PrecioCosto;
            row++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"pedidos_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");
    }

    private IQueryable<Order> ApplyOrderFilters(IQueryable<Order> query, string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas)
    {
        if (allowedBodegas is not null)
        {
            if (!allowedBodegas.Any())
                return query.Where(x => false);
            query = query.Where(x => allowedBodegas.Contains(x.Bodega));
        }

        if (!string.IsNullOrWhiteSpace(bodega)) query = query.Where(x => x.Bodega == bodega);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Estado == estado);
        if (!string.IsNullOrWhiteSpace(fecha) && DateTime.TryParse(fecha, out var fechaDt))
            query = query.Where(x => x.FechaSolicitud.Date == fechaDt.Date);
        if (archivo == "activos") query = query.Where(x => !x.Archivado);
        else if (archivo == "archivados") query = query.Where(x => x.Archivado);
        return query;
    }

    private IQueryable<OrderDetail> ApplyOrderDetailsScope(IQueryable<OrderDetail> query, string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas)
    {
        if (allowedBodegas is not null)
        {
            if (!allowedBodegas.Any())
                return query.Where(x => false);
            query = query.Where(x => allowedBodegas.Contains(x.Order!.Bodega));
        }

        if (!string.IsNullOrWhiteSpace(bodega)) query = query.Where(x => x.Order!.Bodega == bodega);
        if (!string.IsNullOrWhiteSpace(estado)) query = query.Where(x => x.Order!.Estado == estado);
        if (!string.IsNullOrWhiteSpace(fecha) && DateTime.TryParse(fecha, out var fechaDt))
            query = query.Where(x => x.Order!.FechaSolicitud.Date == fechaDt.Date);
        if (archivo == "activos") query = query.Where(x => !x.Order!.Archivado);
        else if (archivo == "archivados") query = query.Where(x => x.Order!.Archivado);
        return query;
    }

    private async Task<bool> BodegaExisteActivaAsync(string? nombre, CancellationToken cancellationToken)
    {
        nombre = (nombre ?? "").Trim();
        if (string.IsNullOrWhiteSpace(nombre)) return false;
        return await _db.Bodegas.AsNoTracking().AnyAsync(x => x.Activa && x.Nombre.ToLower() == nombre.ToLower(), cancellationToken);
    }

    private async Task<List<string>> BuildScopedBodegasAsync(string username, bool isAdmin, CancellationToken cancellationToken)
    {
        if (isAdmin)
            return await _catalogService.GetBodegasActivasAsync(cancellationToken);

        return await _db.UserBodegaAssignments
            .AsNoTracking()
            .Where(x => x.User!.Username == username && x.Bodega!.Activa)
            .Select(x => x.Bodega!.Nombre)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<string>> GetScopedBodegasAsync(CancellationToken cancellationToken)
    {
        var username = User.Identity?.Name ?? "";
        return await BuildScopedBodegasAsync(username, User.IsInRole("admin"), cancellationToken);
    }

    private static string NormalizeScopedBodegaFilter(string? bodega, List<string> scopedBodegas, bool isAdmin)
    {
        if (isAdmin) return bodega ?? "";
        if (string.IsNullOrWhiteSpace(bodega)) return "";
        return scopedBodegas.Contains(bodega) ? bodega : "";
    }

    private async Task<Order?> GetAccessibleOrderAsync(int id, bool includeItems, CancellationToken cancellationToken, bool asNoTracking = false)
    {
        IQueryable<Order> query = _db.Orders;
        if (asNoTracking) query = query.AsNoTracking();
        if (includeItems) query = query.Include(x => x.Items);

        if (!User.IsInRole("admin"))
        {
            var scopedBodegas = await GetScopedBodegasAsync(cancellationToken);
            if (!scopedBodegas.Any()) return null;
            query = query.Where(x => scopedBodegas.Contains(x.Bodega));
        }

        return await query.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    private async Task<List<ResumenProductoViewModel>> BuildResumenProductos(string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas, CancellationToken cancellationToken)
    {
        var query = ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), bodega, fecha, estado, archivo, allowedBodegas);

        return await query.GroupBy(x => new { x.Codigo, x.Producto, x.Proveedor })
            .Select(g => new ResumenProductoViewModel
            {
                Codigo = g.Key.Codigo,
                Producto = g.Key.Producto,
                Proveedor = g.Key.Proveedor,
                PrecioCosto = g.Max(x => x.PrecioCosto),
                TotalPedidos = g.Select(x => x.OrderId).Distinct().Count(),
                TotalCantidad = g.Sum(x => x.Cantidad),
                TotalCosto = g.Sum(x => x.Cantidad * x.PrecioCosto)
            })
            .OrderByDescending(x => x.TotalCosto)
            .ThenBy(x => x.Producto)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<ResumenProveedorViewModel>> BuildResumenProveedores(string? bodega, string? fecha, string? estado, string archivo, List<string>? allowedBodegas, CancellationToken cancellationToken)
    {
        var query = ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), bodega, fecha, estado, archivo, allowedBodegas);

        return await query.GroupBy(x => x.Proveedor)
            .Select(g => new ResumenProveedorViewModel
            {
                Proveedor = g.Key,
                TotalPedidos = g.Select(x => x.OrderId).Distinct().Count(),
                TotalCantidad = g.Sum(x => x.Cantidad),
                TotalCosto = g.Sum(x => x.Cantidad * x.PrecioCosto)
            })
            .OrderByDescending(x => x.TotalCosto)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<DashboardBarItem>> BuildTopProductosChart(List<string>? allowedBodegas, CancellationToken cancellationToken)
    {
        var query = ApplyOrderDetailsScope(_db.OrderDetails.AsNoTracking(), null, null, null, "activos", allowedBodegas);
        var rows = await query.GroupBy(x => x.Producto)
            .Select(g => new { Label = g.Key, Valor = g.Sum(x => x.Cantidad) })
            .OrderByDescending(x => x.Valor)
            .Take(6)
            .ToListAsync(cancellationToken);
        return BuildBars(rows.Select(x => (x.Label, x.Valor)).ToList());
    }

    private async Task<List<DashboardBarItem>> BuildTopBodegasChart(List<string>? allowedBodegas, CancellationToken cancellationToken)
    {
        var query = ApplyOrderFilters(_db.Orders.AsNoTracking(), null, null, null, "activos", allowedBodegas);
        var rows = await query.GroupBy(x => x.Bodega)
            .Select(g => new { Label = g.Key, Valor = g.Count() })
            .OrderByDescending(x => x.Valor)
            .Take(6)
            .ToListAsync(cancellationToken);
        return BuildBars(rows.Select(x => (x.Label, x.Valor)).ToList());
    }

    private async Task<List<DashboardBarItem>> BuildEstadosChart(List<string>? allowedBodegas, CancellationToken cancellationToken)
    {
        var query = ApplyOrderFilters(_db.Orders.AsNoTracking(), null, null, null, "activos", allowedBodegas);
        var rows = await query.GroupBy(x => x.Estado)
            .Select(g => new { Label = g.Key, Valor = g.Count() })
            .OrderByDescending(x => x.Valor)
            .ToListAsync(cancellationToken);
        return BuildBars(rows.Select(x => (x.Label, x.Valor)).ToList());
    }

    private static List<DashboardBarItem> BuildBars(List<(string label, int valor)> rows)
    {
        var max = rows.Any() ? rows.Max(x => x.valor) : 0;
        return rows.Select(x => new DashboardBarItem { Label = x.label, Valor = x.valor, Porcentaje = max == 0 ? 0 : (int)Math.Round((x.valor * 100.0) / max) }).ToList();
    }

    private async Task SyncUserAssignmentsAsync(AppUser user, List<int>? assignedBodegaIds, CancellationToken cancellationToken)
    {
        await _db.Entry(user).Collection(x => x.BodegasAsignadas).LoadAsync(cancellationToken);

        var role = NormalizeRole(user.Rol);
        List<int> finalIds;

        if (role == "bodega")
        {
            finalIds = string.IsNullOrWhiteSpace(user.Bodega)
                ? new List<int>()
                : await _db.Bodegas.AsNoTracking().Where(x => x.Activa && x.Nombre == user.Bodega).Select(x => x.Id).Take(1).ToListAsync(cancellationToken);
        }
        else if (role == "supervisor" || role == "comprador")
        {
            var ids = assignedBodegaIds ?? new List<int>();
            finalIds = await _db.Bodegas.AsNoTracking().Where(x => x.Activa && ids.Contains(x.Id)).Select(x => x.Id).ToListAsync(cancellationToken);
        }
        else
        {
            finalIds = new List<int>();
        }

        var actuales = user.BodegasAsignadas.ToList();
        foreach (var existente in actuales.Where(x => !finalIds.Contains(x.BodegaId)).ToList())
        {
            _db.UserBodegaAssignments.Remove(existente);
        }

        var actualesIds = actuales.Select(x => x.BodegaId).ToHashSet();
        foreach (var id in finalIds.Where(x => !actualesIds.Contains(x)))
        {
            _db.UserBodegaAssignments.Add(new UserBodegaAssignment { UserId = user.Id, BodegaId = id });
        }
    }

    private static string NormalizeRole(string? rol)
    {
        var value = (rol ?? string.Empty).Trim().ToLowerInvariant();
        return DbInitializer.RolesUsuario.Contains(value) ? value : "bodega";
    }

    private static ProductAdminViewModel MapProduct(Product x) => new()
    {
        Id = x.Id,
        Codigo = x.Codigo,
        Producto = x.Producto,
        Proveedor = x.Proveedor,
        PrecioCosto = x.PrecioCosto,
        Estado = string.IsNullOrWhiteSpace(x.Estado) ? ProductStates.Activo : x.Estado
    };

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

    private static decimal ParseCostoCell(IXLCell cell)
    {
        if (cell.TryGetValue<decimal>(out var decimalValue))
            return decimal.Round(decimalValue, 2);

        var raw = cell.GetString().Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return 0m;

        raw = raw.Replace("L", "", StringComparison.OrdinalIgnoreCase).Replace(",", "").Trim();
        if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            return decimal.Round(value, 2);
        if (decimal.TryParse(cell.GetString().Trim(), NumberStyles.Any, CultureInfo.CurrentCulture, out value))
            return decimal.Round(value, 2);
        return 0m;
    }

    private static string NormalizeProductState(string? estado)
    {
        var value = (estado ?? string.Empty).Trim().ToUpperInvariant();
        return ProductStates.All.Contains(value) ? value : ProductStates.Activo;
    }
}
