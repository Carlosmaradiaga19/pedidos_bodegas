using Microsoft.EntityFrameworkCore;

namespace PedidosBodegasNetFull.Models;

public class AppDbContext : DbContext
{
    public DbSet<BodegaConfig> Bodegas => Set<BodegaConfig>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderDetail> OrderDetails => Set<OrderDetail>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserBodegaAssignment> UserBodegaAssignments => Set<UserBodegaAssignment>();
    public DbSet<BitacoraEntry> Bitacora => Set<BitacoraEntry>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BodegaConfig>().HasIndex(x => x.Nombre).IsUnique();
        modelBuilder.Entity<BodegaConfig>().Property(x => x.Activa).HasDefaultValue(true);

        modelBuilder.Entity<Product>().HasIndex(x => x.Codigo).IsUnique();
        modelBuilder.Entity<Product>().HasIndex(x => new { x.Estado, x.Proveedor });
        modelBuilder.Entity<Product>().Property(x => x.Estado).HasDefaultValue(ProductStates.Activo);
        modelBuilder.Entity<Product>().Property(x => x.PrecioCosto).HasPrecision(18, 2).HasDefaultValue(0m);

        modelBuilder.Entity<AppUser>().HasIndex(x => x.Username).IsUnique();
        modelBuilder.Entity<AppUser>().HasIndex(x => new { x.Rol, x.Bodega });
        modelBuilder.Entity<AppUser>().Property(x => x.ForcePasswordChange).HasDefaultValue(true);
        modelBuilder.Entity<AppUser>().Property(x => x.PuedeRecibirPedidoAlmacen).HasDefaultValue(false);
        modelBuilder.Entity<AppUser>().Property(x => x.PuedeRecibirCompraDirecta).HasDefaultValue(false);

        modelBuilder.Entity<UserBodegaAssignment>().HasIndex(x => new { x.UserId, x.BodegaId }).IsUnique();
        modelBuilder.Entity<UserBodegaAssignment>().HasIndex(x => x.BodegaId);

        modelBuilder.Entity<Order>().HasIndex(x => new { x.Bodega, x.FechaSolicitud });
        modelBuilder.Entity<Order>().HasIndex(x => new { x.Estado, x.Archivado });
        modelBuilder.Entity<Order>().HasIndex(x => x.TipoPedido);
        modelBuilder.Entity<Order>().Property(x => x.TipoPedido).HasDefaultValue(OrderTypes.Almacen);
        modelBuilder.Entity<Order>().HasIndex(x => x.CreadoEn);

        modelBuilder.Entity<OrderDetail>().HasIndex(x => x.OrderId);
        modelBuilder.Entity<OrderDetail>().HasIndex(x => new { x.Proveedor, x.Codigo });
        modelBuilder.Entity<OrderDetail>().Property(x => x.PrecioCosto).HasPrecision(18, 2).HasDefaultValue(0m);

        modelBuilder.Entity<BitacoraEntry>().HasIndex(x => x.Fecha);

        modelBuilder.Entity<UserBodegaAssignment>()
            .HasOne(x => x.User)
            .WithMany(x => x.BodegasAsignadas)
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<UserBodegaAssignment>()
            .HasOne(x => x.Bodega)
            .WithMany(x => x.UserAssignments)
            .HasForeignKey(x => x.BodegaId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<OrderDetail>()
            .HasOne(x => x.Order)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<OrderDetail>()
            .HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
