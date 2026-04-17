PAQUETE FINAL PARA WINDOWS SERVER + IIS + SQL SERVER

1) SQL SERVER
- Ejecuta sql\01_Crear_Base_PedidosBodegas.sql en tu SQL Server.
- Edita appsettings.Production.json y coloca tu cadena real en Database:SqlServerConnection.

2) PUBLICAR
- En el servidor o en tu PC con .NET 10:
  powershell -ExecutionPolicy Bypass -File .\scripts\Publicar-En-Server.ps1

3) COPIAR A IIS
- Copia el contenido de publish a C:\Sites\PedidosBodegas
- Copia también web.config dentro de C:\Sites\PedidosBodegas
- Crea C:\Sites\PedidosBodegas\logs

4) IIS
- Instala IIS
- Instala .NET 10 Hosting Bundle
- Crea el sitio:
  powershell -ExecutionPolicy Bypass -File .\scripts\Crear-Sitio-IIS.ps1 -SiteName "PedidosBodegas" -PhysicalPath "C:\Sites\PedidosBodegas" -Port 80

5) ARRANQUE LIMPIO
- La app crea SOLO el usuario admin al primer arranque
- No crea bodegas ni usuarios de bodega
- Credenciales iniciales:
  usuario: admin
  clave: Admin#2026Seg!

6) PRIMER USO
- Entra como admin
- Crea bodegas manualmente
- Crea usuarios manualmente
- Asigna bodegas a supervisores y compradores
- Importa el catálogo
