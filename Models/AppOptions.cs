namespace PedidosBodegasNetFull.Models;

public sealed class DatabaseOptions
{
    public string Provider { get; set; } = "Sqlite";
    public string SqlitePath { get; set; } = "App_Data/pedidos_bodegas.db";
    public string SqlServerConnection { get; set; } = "";
    public string MariaDbConnection { get; set; } = "";
}

public sealed class PerformanceOptions
{
    public int DbContextPoolSize { get; set; } = 256;
    public int RateLimitPerMinute { get; set; } = 120;
    public int LoginRateLimitPerMinute { get; set; } = 20;
    public int OrderPostRateLimitPerMinute { get; set; } = 30;
    public int ImportRateLimitPerMinute { get; set; } = 8;
}


public sealed class HostingBehaviorOptions
{
    public bool EnforceHttps { get; set; } = true;
    public bool SecureCookies { get; set; } = true;
    public bool EnableSwagger { get; set; } = false;
}
