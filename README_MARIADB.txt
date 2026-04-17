PEDIDOS BODEGAS - MARIADB

1) Edita appsettings.Production.json o usa variables de entorno:
   Database__Provider=MariaDb
   Database__MariaDbConnection=Server=IP_MARIADB;Port=3306;Database=pedidosbodegas;User ID=pedidos_user;Password=TU_PASSWORD;Allow User Variables=True;Character Set=utf8mb4;SslMode=None;Pooling=True;MaximumPoolSize=200;ConnectionTimeout=15;DefaultCommandTimeout=60;

2) La app crea las tablas automáticamente al iniciar.

3) Usuario inicial:
   admin
   Admin#2026Seg!

4) Para migrar datos desde SQLite a MariaDB, primero arranca una base vacía en MariaDB y luego importa catálogo, usuarios y pedidos por carga administrativa o script de migración.
