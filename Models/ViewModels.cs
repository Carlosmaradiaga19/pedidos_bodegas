using System.ComponentModel.DataAnnotations;

namespace PedidosBodegasNetFull.Models;

public class LoginViewModel
{
    [Required] public string Username { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
}

public class ChangePasswordViewModel
{
    [Required, DataType(DataType.Password)] public string Actual { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Nueva { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Confirmacion { get; set; } = "";
}

public class ProductQuantityInput
{
    public int ProductId { get; set; }
    public string Codigo { get; set; } = "";
    public string Producto { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public decimal PrecioCosto { get; set; }
    public string Estado { get; set; } = ProductStates.Activo;
    public int? Cantidad { get; set; }
    public decimal SubtotalCosto => (Cantidad ?? 0) * PrecioCosto;
}

public class CreateOrderViewModel
{
    public int? OrderId { get; set; }
    public bool EsEdicion { get; set; }
    [Required] public string Bodega { get; set; } = "";
    [Required, DataType(DataType.Date)] public DateTime Fecha { get; set; } = DateTime.Today;
    public string Prioridad { get; set; } = "media";
    public string TipoPedido { get; set; } = OrderTypes.Almacen;
    [DataType(DataType.Date)] public DateTime? FechaEntregaEstimada { get; set; }
    public string Observaciones { get; set; } = "";
    public List<ProductQuantityInput> Productos { get; set; } = new();
}

public class OrderItemDisplayViewModel
{
    public string Codigo { get; set; } = "";
    public string Producto { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public decimal PrecioCosto { get; set; }
    public int Cantidad { get; set; }
    public decimal TotalCosto => Cantidad * PrecioCosto;
}

public class ProviderTotalViewModel
{
    public string Proveedor { get; set; } = "";
    public int TotalCantidad { get; set; }
    public decimal TotalCosto { get; set; }
}

public class OrderDisplayViewModel
{
    public int Id { get; set; }
    public string Bodega { get; set; } = "";
    public DateTime FechaSolicitud { get; set; }
    public DateTime CreadoEn { get; set; }
    public string Estado { get; set; } = "";
    public string Observaciones { get; set; } = "";
    public bool Archivado { get; set; }
    public string Prioridad { get; set; } = "";
    public string TipoPedido { get; set; } = OrderTypes.Almacen;
    public DateTime? FechaEntregaEstimada { get; set; }
    public bool Aprobado { get; set; }
    public string AprobadoPor { get; set; } = "";
    public string CreadoPorUsername { get; set; } = "";
    public List<OrderItemDisplayViewModel> Items { get; set; } = new();
    public List<ProviderTotalViewModel> TotalesPorProveedor { get; set; } = new();
    public int TotalItems => Items.Count;
    public int TotalUnidades => Items.Sum(x => x.Cantidad);
    public decimal TotalCostoPedido => Items.Sum(x => x.TotalCosto);
}

public class DashboardBarItem
{
    public string Label { get; set; } = "";
    public int Valor { get; set; }
    public int Porcentaje { get; set; }
}

public class ResumenProductoViewModel
{
    public string Codigo { get; set; } = "";
    public string Producto { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public decimal PrecioCosto { get; set; }
    public int TotalPedidos { get; set; }
    public int TotalCantidad { get; set; }
    public decimal TotalCosto { get; set; }
}

public class ResumenProveedorViewModel
{
    public string Proveedor { get; set; } = "";
    public int TotalPedidos { get; set; }
    public int TotalCantidad { get; set; }
    public decimal TotalCosto { get; set; }
}


public class BodegaAdminViewModel
{
    public int Id { get; set; }
    [Required] public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
}

public class BodegaOptionViewModel
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
}

public class ProductAdminViewModel
{
    public int Id { get; set; }
    [Required] public string Codigo { get; set; } = "";
    [Required] public string Producto { get; set; } = "";
    [Required] public string Proveedor { get; set; } = "";
    [Range(0, 999999999)] public decimal PrecioCosto { get; set; }
    [Required] public string Estado { get; set; } = ProductStates.Activo;
}

public class AdminDashboardViewModel
{
    public bool CanManageCatalog { get; set; } = true;
    public bool CanManageUsers { get; set; } = true;
    public bool IsRestrictedToAssignments { get; set; }
    public string ScopeTitle { get; set; } = "Dashboard administrativo";
    public List<string> AssignedBodegas { get; set; } = new();

    public List<ProductAdminViewModel> Productos { get; set; } = new();
    public ProductAdminViewModel NuevoProducto { get; set; } = new();
    public List<OrderDisplayViewModel> PedidosRecientes { get; set; } = new();
    public List<ResumenProductoViewModel> ResumenProductos { get; set; } = new();
    public List<ResumenProveedorViewModel> ResumenProveedores { get; set; } = new();
    public List<BitacoraEntry> Bitacora { get; set; } = new();
    public List<DashboardBarItem> TopProductosChart { get; set; } = new();
    public List<DashboardBarItem> TopBodegasChart { get; set; } = new();
    public List<DashboardBarItem> EstadosChart { get; set; } = new();

    public int TotalProductos { get; set; }
    public int TotalProductosActivos { get; set; }
    public int TotalProductosInactivos { get; set; }
    public int TotalProductosBloqueados { get; set; }
    public int TotalPedidos { get; set; }
    public int TotalUnidades { get; set; }
    public decimal TotalCostoSolicitado { get; set; }
    public int TotalBodegasConPedidos { get; set; }
    public int TotalPendientes { get; set; }
    public int TotalArchivados { get; set; }

    public string FiltroBodega { get; set; } = "";
    public string FiltroFecha { get; set; } = "";
    public string FiltroEstado { get; set; } = "";
    public string FiltroArchivo { get; set; } = "activos";
    public List<string> Bodegas { get; set; } = new();
    public List<string> EstadosPedido { get; set; } = new();
    public List<string> EstadosArchivo { get; set; } = ["activos", "archivados", "todos"];
    public List<string> EstadosProducto { get; set; } = ProductStates.All.ToList();
}

public class UserEditViewModel
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    [Required] public string Nombre { get; set; } = "";
    [Required] public string Rol { get; set; } = "bodega";
    public string Bodega { get; set; } = "";
    [EmailAddress] public string Email { get; set; } = "";
    [Required] public string Password { get; set; } = "";
    public bool PuedeRecibirPedidoAlmacen { get; set; }
    public bool PuedeRecibirCompraDirecta { get; set; }
    public List<int> AssignedBodegaIds { get; set; } = new();
    public List<string> AssignedBodegaNombres { get; set; } = new();
}

public class UsersPageViewModel
{
    public List<UserEditViewModel> Usuarios { get; set; } = new();
    public List<string> Bodegas { get; set; } = new();
    public List<BodegaAdminViewModel> CatalogoBodegas { get; set; } = new();
    public List<BodegaOptionViewModel> BodegaOpciones { get; set; } = new();
    public UserEditViewModel NuevoUsuario { get; set; } = new();
    public BodegaAdminViewModel NuevaBodega { get; set; } = new() { Activa = true };
}
