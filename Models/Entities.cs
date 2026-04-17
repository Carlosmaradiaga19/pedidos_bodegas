namespace PedidosBodegasNetFull.Models;

public static class ProductStates
{
    public const string Activo = "ACTIVO";
    public const string Inactivo = "INACTIVO";
    public const string Bloqueado = "BLOQUEADO";
    public static readonly string[] All = [Activo, Inactivo, Bloqueado];
}


public static class OrderTypes
{
    public const string Almacen = "pedido almacen";
    public const string CompraDirecta = "compra directa";
    public static readonly string[] All = [Almacen, CompraDirecta];
}


public class BodegaConfig
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
    public List<UserBodegaAssignment> UserAssignments { get; set; } = new();
}

public class Product
{
    public int Id { get; set; }
    public string Codigo { get; set; } = "";
    public string Producto { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public decimal PrecioCosto { get; set; }
    public string Estado { get; set; } = ProductStates.Activo;
}

public class Order
{
    public int Id { get; set; }
    public string Bodega { get; set; } = "";
    public DateTime FechaSolicitud { get; set; }
    public DateTime CreadoEn { get; set; }
    public string Estado { get; set; } = "pendiente";
    public string Observaciones { get; set; } = "";
    public bool Archivado { get; set; }
    public string Prioridad { get; set; } = "media";
    public string TipoPedido { get; set; } = OrderTypes.Almacen;
    public DateTime? FechaEntregaEstimada { get; set; }
    public bool Aprobado { get; set; }
    public string AprobadoPor { get; set; } = "";
    public string CreadoPorUsername { get; set; } = "";
    public List<OrderDetail> Items { get; set; } = new();
}

public class OrderDetail
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public string Codigo { get; set; } = "";
    public string Producto { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public decimal PrecioCosto { get; set; }
    public int Cantidad { get; set; }

    public Order? Order { get; set; }
    public Product? Product { get; set; }
}

public class AppUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Rol { get; set; } = "";
    public string Bodega { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Email { get; set; } = "";
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
    public bool ForcePasswordChange { get; set; } = true;
    public bool PuedeRecibirPedidoAlmacen { get; set; } = false;
    public bool PuedeRecibirCompraDirecta { get; set; } = false;
    public List<UserBodegaAssignment> BodegasAsignadas { get; set; } = new();
}


public class UserBodegaAssignment
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int BodegaId { get; set; }

    public AppUser? User { get; set; }
    public BodegaConfig? Bodega { get; set; }
}

public class BitacoraEntry
{
    public int Id { get; set; }
    public DateTime Fecha { get; set; }
    public string Usuario { get; set; } = "";
    public string Accion { get; set; } = "";
    public string Detalle { get; set; } = "";
}
