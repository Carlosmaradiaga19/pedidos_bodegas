# Pedidos Bodegas .NET 10 - alto flujo

Esta versión está preparada para crecer mejor que la edición básica.

## Mejoras principales

- Soporte para **SQLite** (pruebas/local) y **SQL Server** (recomendado para 150+ usuarios)
- **DbContext pooling** para reutilizar contextos EF Core
- **rate limiting** para login, envío de pedidos e importaciones
- **response compression**
- consultas de lectura con **AsNoTracking**
- **índices** extra para pedidos, detalles, productos y usuarios
- caché corta para **productos activos** y **bodegas activas**
- cola en segundo plano para **notificaciones por correo**
- cookies y antiforgery más seguras en producción

## Recomendación para 150+ usuarios

Usa **SQL Server** en producción.

### appsettings.Production.json

```json
"Database": {
  "Provider": "MariaDb",
  "MariaDbConnection": "Server=TU_IP_MARIADB;Port=3306;Database=pedidosbodegas;User ID=pedidos_user;Password=TU_PASSWORD_SEGURA;Allow User Variables=True;Character Set=utf8mb4;SslMode=None;Pooling=True;MaximumPoolSize=200;ConnectionTimeout=15;DefaultCommandTimeout=60;"
}
```

## Desarrollo local

```bash
DOTNET_ENVIRONMENT=Development dotnet restore PedidosBodegasNetFull.csproj
DOTNET_ENVIRONMENT=Development dotnet run --project PedidosBodegasNetFull.csproj --urls "http://localhost:5180"
```

## Producción con IIS

1. Instala IIS
2. Instala **.NET 10 Hosting Bundle**
3. Publica con `dotnet publish -c Release`
4. Copia la carpeta `publish` al servidor
5. Usa `appsettings.Production.json`
6. Configura el Application Pool en **No Managed Code**

## SMTP

Si el correo falla, el pedido **no se pierde**. La notificación queda desacoplada del guardado del pedido.

## Notas

- SQLite queda bien para pruebas y pocos usuarios.
- Para uso serio o 150+ usuarios concurrentes, cambia a SQL Server.
- Cambia las contraseñas iniciales apenas entres.

## Nuevo: supervisores y compradores por bodegas asignadas

- Se agregó el rol **comprador**
- Los roles **supervisor** y **comprador** pueden tener **múltiples bodegas asignadas**
- Su panel muestra **solo los pedidos** de esas bodegas asignadas
- El administrador puede gestionar estas asignaciones desde **Admin > Usuarios**


## Notificaciones por bodegas asignadas
- Si un usuario con rol `supervisor` o `comprador` tiene correo y una o más bodegas asignadas, recibirá las notificaciones solo de esas bodegas.
- `NotificationToEmail` sigue funcionando como correo central si `IncludeCentralNotification` está en `true`.
- Puedes desactivar el correo central dejando `IncludeCentralNotification` en `false`.


## Inicio limpio
Esta versión inicia solo con el usuario administrador.

- Usuario: `admin`
- Contraseña inicial: `Admin#2026Seg!`

No trae bodegas ni usuarios de bodega precargados. Debes crear primero las bodegas desde **Admin > Usuarios**, y luego crear los demás usuarios manualmente.


## API integrada

Esta versión también expone una API integrada.

- Swagger en desarrollo: `/swagger`
- Documento corto: `README_API_INTEGRADA.md`



## Cambio obligatorio de contraseña

- El usuario **admin** inicia con contraseña temporal `Admin#2026Seg!`.
- Al primer ingreso, el sistema obliga a cambiar la contraseña antes de continuar.
- Los usuarios creados o reiniciados por administración también quedan marcados para cambio obligatorio al primer inicio de sesión.


## MariaDB

- Archivo de ejemplo: `appsettings.MariaDb.example.json`
- Script de creación: `mariadb_setup.sql`
- Guía rápida: `README_MARIADB.txt`
