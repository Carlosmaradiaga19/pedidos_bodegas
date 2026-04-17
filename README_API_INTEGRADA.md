# App web + API integrada

Esta versión mantiene la app web normal y además expone una API integrada.

## Cómo probar la API
1. Corre la app normalmente.
2. En desarrollo, abre `/swagger`.
3. Desde ahí puedes probar endpoints JSON.

Ejemplo local:
- `http://localhost:5180/swagger`

## Endpoints principales

### Auth
- `POST /api/auth/login`
- `GET /api/auth/me`
- `POST /api/auth/logout`

### Catálogo
- `GET /api/catalog/bodegas`
- `POST /api/catalog/bodegas` (admin)
- `GET /api/catalog/productos`
- `POST /api/catalog/productos` (admin)
- `PUT /api/catalog/productos/{id}` (admin)

### Pedidos
- `POST /api/orders` (bodega)
- `GET /api/orders/mine` (bodega)
- `GET /api/orders/assigned` (admin/supervisor/comprador)
- `GET /api/orders/{id}`
- `PUT /api/orders/{id}/status` (admin/supervisor/comprador)
- `POST /api/orders/{id}/approve` (admin/supervisor/comprador)

### Reportes
- `GET /api/reports/providers`
- `GET /api/reports/products`

### Usuarios
- `GET /api/users` (admin)
- `POST /api/users` (admin)
- `PUT /api/users/{id}/assignments` (admin)

## Seguridad en esta versión
- La API usa la misma autenticación por cookie de la app web.
- Está pensada para trabajar integrada con la web actual.
- Si después quieres integración móvil o externa con tokens JWT, se puede agregar encima de esta base.


## Cambio obligatorio de contraseña

- `POST /api/auth/login` ahora devuelve `mustChangePassword` cuando el usuario debe cambiar su clave.
- `POST /api/auth/change-password` permite actualizar la contraseña y obliga a iniciar sesión de nuevo.
- Los usuarios creados, reiniciados o el admin inicial quedan marcados para cambio obligatorio al primer ingreso.
