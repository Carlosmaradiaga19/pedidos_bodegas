using System.ComponentModel.DataAnnotations;

namespace PedidosBodegasNetFull.Models;

public class ApiLoginRequest
{
    [Required] public string Username { get; set; } = "";
    [Required] public string Password { get; set; } = "";
}

public class ApiAuthUserResponse
{
    public int UserId { get; set; }
    public string Username { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Rol { get; set; } = "";
    public string Email { get; set; } = "";
    public string BodegaPrincipal { get; set; } = "";
    public bool MustChangePassword { get; set; }
    public List<string> BodegasAsignadas { get; set; } = new();
}

public class ApiChangePasswordRequest
{
    [Required] public string Actual { get; set; } = "";
    [Required] public string Nueva { get; set; } = "";
    [Required] public string Confirmacion { get; set; } = "";
}

public class ApiOrderCreateRequest
{
    [Required] public DateTime Fecha { get; set; } = DateTime.Today;
    public string Prioridad { get; set; } = "media";
    public DateTime? FechaEntregaEstimada { get; set; }
    public string Observaciones { get; set; } = "";
    public List<ApiOrderCreateItemRequest> Detalles { get; set; } = new();
}

public class ApiOrderCreateItemRequest
{
    public int ProductId { get; set; }
    public int Cantidad { get; set; }
}

public class ApiProductUpsertRequest
{
    [Required] public string Codigo { get; set; } = "";
    [Required] public string Producto { get; set; } = "";
    [Required] public string Proveedor { get; set; } = "";
    [Range(0, 999999999)] public decimal PrecioCosto { get; set; }
    [Required] public string Estado { get; set; } = ProductStates.Activo;
}

public class ApiBodegaUpsertRequest
{
    [Required] public string Nombre { get; set; } = "";
    public bool Activa { get; set; } = true;
}

public class ApiUserCreateRequest
{
    [Required] public string Username { get; set; } = "";
    [Required] public string Nombre { get; set; } = "";
    [Required] public string Rol { get; set; } = "bodega";
    public string Bodega { get; set; } = "";
    [EmailAddress] public string Email { get; set; } = "";
    [Required] public string Password { get; set; } = "";
    public List<int> AssignedBodegaIds { get; set; } = new();
}

public class ApiOrderStatusRequest
{
    [Required] public string Estado { get; set; } = "pendiente";
}

public static class ApiMappings
{
    public static ApiAuthUserResponse ToApiAuthUser(this AppUser user)
    {
        return new ApiAuthUserResponse
        {
            UserId = user.Id,
            Username = user.Username,
            Nombre = user.Nombre,
            Rol = user.Rol,
            Email = user.Email,
            BodegaPrincipal = user.Bodega,
            MustChangePassword = user.ForcePasswordChange,
            BodegasAsignadas = user.BodegasAsignadas
                .Where(x => x.Bodega != null && x.Bodega.Activa)
                .Select(x => x.Bodega!.Nombre)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x)
                .ToList()
        };
    }

    public static object ToApi(this Product product)
    {
        return new
        {
            product.Id,
            product.Codigo,
            product.Producto,
            product.Proveedor,
            product.PrecioCosto,
            product.Estado
        };
    }

    public static object ToApi(this BodegaConfig bodega)
    {
        return new
        {
            bodega.Id,
            bodega.Nombre,
            bodega.Activa
        };
    }

    public static object ToApiSummary(this Order order)
    {
        var items = order.Items.Select(i => new
        {
            i.Id,
            i.ProductId,
            i.Codigo,
            i.Producto,
            i.Proveedor,
            i.PrecioCosto,
            i.Cantidad,
            TotalCosto = i.PrecioCosto * i.Cantidad
        }).ToList();

        var totalesPorProveedor = items
            .GroupBy(i => string.IsNullOrWhiteSpace(i.Proveedor) ? "Sin proveedor" : i.Proveedor)
            .Select(g => new
            {
                Proveedor = g.Key,
                TotalCantidad = g.Sum(x => x.Cantidad),
                TotalCosto = g.Sum(x => x.TotalCosto)
            })
            .OrderByDescending(x => x.TotalCosto)
            .ToList();

        return new
        {
            order.Id,
            order.Bodega,
            order.FechaSolicitud,
            order.CreadoEn,
            order.Estado,
            order.Observaciones,
            order.Archivado,
            order.Prioridad,
            order.FechaEntregaEstimada,
            order.Aprobado,
            order.AprobadoPor,
            order.CreadoPorUsername,
            TotalItems = items.Count,
            TotalUnidades = items.Sum(x => x.Cantidad),
            TotalCostoPedido = items.Sum(x => x.TotalCosto),
            Items = items,
            TotalesPorProveedor = totalesPorProveedor
        };
    }
}
