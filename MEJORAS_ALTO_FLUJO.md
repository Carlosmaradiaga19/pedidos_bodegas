# Mejoras aplicadas

## Escalabilidad
- Soporte para SQL Server y SQLite
- DbContext pooling
- Índices extra en tablas críticas
- Caché corta para catálogo activo y bodegas activas
- Cola de correo en segundo plano
- Reducción de valores enviados en el formulario de pedidos

## Seguridad
- Rate limiting en login, pedidos e importaciones
- Antiforgery global para formularios POST
- Cookies seguras en producción
- Encabezados de seguridad básicos
- Contraseñas nuevas y resets de al menos 8 caracteres

## Operación
- appsettings.Production.json orientado a SQL Server
- README actualizado para despliegue de alto flujo
