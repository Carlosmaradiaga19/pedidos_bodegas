/* Ejecuta esto en SQL Server Management Studio */
IF DB_ID('PedidosBodegas') IS NULL
BEGIN
    CREATE DATABASE PedidosBodegas;
END
GO

USE PedidosBodegas;
GO

/* La aplicación crea las tablas al primer arranque con EnsureCreated().
   Si prefieres, puedes crear un login SQL y asignarlo aquí. */

/* Ejemplo opcional:
CREATE LOGIN pedidos_app WITH PASSWORD = 'Cambiar_Esta_Clave_2026!';
GO
USE PedidosBodegas;
GO
CREATE USER pedidos_app FOR LOGIN pedidos_app;
GO
ALTER ROLE db_owner ADD MEMBER pedidos_app;
GO
*/
