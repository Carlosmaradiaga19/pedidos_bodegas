using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Data;

public static class DbInitializer
{
    public static readonly string[] BodegasIniciales =
    [
        "bodega Tgu 5035",
        "bodega Sps 5036",
        "bodega choluteca 5255",
        "bodega juticalpa 5253",
        "bodega Copan 5252",
        "bodega Ceiba 5254"
    ];

    public static readonly string[] EstadosPedido =
    [
        "pendiente", "aprobado", "en compra", "comprado", "entregado", "rechazado"
    ];

    public static readonly string[] RolesUsuario =
    [
        "admin", "supervisor", "comprador", "bodega"
    ];

    public static readonly string[] Prioridades =
    [
        "baja", "media", "alta", "urgente"
    ];

    public static readonly string[] TiposPedido =
    [
        OrderTypes.Almacen, OrderTypes.CompraDirecta
    ];

    public static async Task InitializeAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();

        if (db.Database.IsSqlite())
        {
            await EnsureLegacySchemaSqliteAsync(db);
        }

        if (!await db.Bodegas.AnyAsync())
        {
            await db.SaveChangesAsync();
        }

        if (!await db.Users.AnyAsync())
        {
            var hasher = new PasswordHasher<AppUser>();
            var admin = new AppUser
            {
                Username = "admin",
                Nombre = "Administrador de compras",
                Rol = "admin",
                Bodega = "",
                Email = "",
                PasswordHash = "",
                ForcePasswordChange = true
            };

            admin.PasswordHash = hasher.HashPassword(admin, "Admin#2026Seg!");

            db.Users.Add(admin);
            await db.SaveChangesAsync();
        }
    }

    private static async Task EnsureLegacySchemaSqliteAsync(AppDbContext db)
    {
        await EnsureColumnAsync(db, "Products", "Estado", $"TEXT NOT NULL DEFAULT '{ProductStates.Activo}'");
        await EnsureColumnAsync(db, "Products", "PrecioCosto", "REAL NOT NULL DEFAULT 0");
        await db.Database.ExecuteSqlRawAsync("UPDATE Products SET Estado = {0} WHERE Estado IS NULL OR TRIM(Estado) = '';", ProductStates.Activo);

        await EnsureColumnAsync(db, "Orders", "Observaciones", "TEXT NOT NULL DEFAULT ''");
        await EnsureColumnAsync(db, "Orders", "Archivado", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(db, "Orders", "Prioridad", "TEXT NOT NULL DEFAULT 'media'");
        await EnsureColumnAsync(db, "Orders", "TipoPedido", "TEXT NOT NULL DEFAULT 'pedido almacen'");
        await EnsureColumnAsync(db, "Orders", "FechaEntregaEstimada", "TEXT NULL");
        await EnsureColumnAsync(db, "Orders", "Aprobado", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(db, "Orders", "AprobadoPor", "TEXT NOT NULL DEFAULT ''");
        await EnsureColumnAsync(db, "Orders", "CreadoPorUsername", "TEXT NOT NULL DEFAULT ''");

        await EnsureColumnAsync(db, "OrderDetails", "Codigo", "TEXT NOT NULL DEFAULT ''");
        await EnsureColumnAsync(db, "OrderDetails", "Producto", "TEXT NOT NULL DEFAULT ''");
        await EnsureColumnAsync(db, "OrderDetails", "Proveedor", "TEXT NOT NULL DEFAULT ''");
        await EnsureColumnAsync(db, "OrderDetails", "PrecioCosto", "REAL NOT NULL DEFAULT 0");

        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE OrderDetails
            SET Codigo = COALESCE((SELECT Codigo FROM Products WHERE Products.Id = OrderDetails.ProductId), '')
            WHERE IFNULL(TRIM(Codigo), '') = '';");

        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE OrderDetails
            SET Producto = COALESCE((SELECT Producto FROM Products WHERE Products.Id = OrderDetails.ProductId), '')
            WHERE IFNULL(TRIM(Producto), '') = '';");

        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE OrderDetails
            SET Proveedor = COALESCE((SELECT Proveedor FROM Products WHERE Products.Id = OrderDetails.ProductId), '')
            WHERE IFNULL(TRIM(Proveedor), '') = '';");

        await db.Database.ExecuteSqlRawAsync(@"
            UPDATE OrderDetails
            SET PrecioCosto = COALESCE((SELECT PrecioCosto FROM Products WHERE Products.Id = OrderDetails.ProductId), 0)
            WHERE IFNULL(PrecioCosto, 0) = 0;");

        await EnsureTableBodegasAsync(db);
        await EnsureTableUserBodegaAssignmentsAsync(db);
        await EnsureColumnAsync(db, "Users", "Email", "TEXT NOT NULL DEFAULT ''");
        await EnsureColumnAsync(db, "Users", "FailedAttempts", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(db, "Users", "LockedUntil", "TEXT NULL");
        await EnsureColumnAsync(db, "Users", "ForcePasswordChange", "INTEGER NOT NULL DEFAULT 1");
        await EnsureColumnAsync(db, "Users", "PuedeRecibirPedidoAlmacen", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(db, "Users", "PuedeRecibirCompraDirecta", "INTEGER NOT NULL DEFAULT 0");
        await db.Database.ExecuteSqlRawAsync("UPDATE Users SET PuedeRecibirPedidoAlmacen = 1, PuedeRecibirCompraDirecta = 1 WHERE Rol = 'comprador' AND IFNULL(PuedeRecibirPedidoAlmacen, 0) = 0 AND IFNULL(PuedeRecibirCompraDirecta, 0) = 0;");

        await BackfillUserAssignmentsAsync(db);
    }


    private static async Task EnsureTableUserBodegaAssignmentsAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS UserBodegaAssignments (
                Id INTEGER NOT NULL CONSTRAINT PK_UserBodegaAssignments PRIMARY KEY AUTOINCREMENT,
                UserId INTEGER NOT NULL,
                BodegaId INTEGER NOT NULL,
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE,
                FOREIGN KEY (BodegaId) REFERENCES Bodegas(Id) ON DELETE CASCADE
            );");

        await db.Database.ExecuteSqlRawAsync(@"
            CREATE UNIQUE INDEX IF NOT EXISTS IX_UserBodegaAssignments_UserId_BodegaId ON UserBodegaAssignments (UserId, BodegaId);");

        await db.Database.ExecuteSqlRawAsync(@"
            CREATE INDEX IF NOT EXISTS IX_UserBodegaAssignments_BodegaId ON UserBodegaAssignments (BodegaId);");
    }

    private static async Task BackfillUserAssignmentsAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(@"
            INSERT OR IGNORE INTO UserBodegaAssignments (UserId, BodegaId)
            SELECT u.Id, b.Id
            FROM Users u
            JOIN Bodegas b ON b.Nombre = u.Bodega
            WHERE IFNULL(TRIM(u.Bodega), '') <> '';
        ");
    }

    private static async Task EnsureTableBodegasAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS Bodegas (
                Id INTEGER NOT NULL CONSTRAINT PK_Bodegas PRIMARY KEY AUTOINCREMENT,
                Nombre TEXT NOT NULL,
                Activa INTEGER NOT NULL DEFAULT 1
            );");

        await db.Database.ExecuteSqlRawAsync(@"
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Bodegas_Nombre ON Bodegas (Nombre);");

    }

    private static async Task EnsureColumnAsync(AppDbContext db, string tableName, string columnName, string sqlDefinition)
    {
        await using var conn = (SqliteConnection)db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info('{tableName}');";
        await using var reader = await cmd.ExecuteReaderAsync();
        var columns = new List<string>();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(1));
        }
        await reader.CloseAsync();

        if (!columns.Contains(columnName, StringComparer.OrdinalIgnoreCase))
        {
            await db.Database.ExecuteSqlRawAsync($"ALTER TABLE {tableName} ADD COLUMN {columnName} {sqlDefinition};");
        }
    }
}
