using System.IO.Compression;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;
using PedidosBodegasNetFull.Services;

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();

builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));
builder.Services.Configure<PerformanceOptions>(builder.Configuration.GetSection("Performance"));
builder.Services.Configure<SmtpNotificationOptions>(builder.Configuration.GetSection("SmtpNotifications"));
builder.Services.Configure<HostingBehaviorOptions>(builder.Configuration.GetSection("HostingBehavior"));

var databaseOptions = builder.Configuration.GetSection("Database").Get<DatabaseOptions>() ?? new DatabaseOptions();
var performanceOptions = builder.Configuration.GetSection("Performance").Get<PerformanceOptions>() ?? new PerformanceOptions();
var hostingBehaviorOptions = builder.Configuration.GetSection("HostingBehavior").Get<HostingBehaviorOptions>() ?? new HostingBehaviorOptions
{
    EnforceHttps = !isDevelopment,
    SecureCookies = !isDevelopment,
    EnableSwagger = isDevelopment
};

builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.Configure<FormOptions>(options =>
{
    options.ValueCountLimit = 10000;
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartBodyLengthLimit = 50 * 1024 * 1024;
});

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "PedidosBodegas.AntiForgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = hostingBehaviorOptions.SecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.None;
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = performanceOptions.RateLimitPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.AddFixedWindowLimiter("login", limiterOptions =>
    {
        limiterOptions.PermitLimit = performanceOptions.LoginRateLimitPerMinute;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueLimit = 0;
        limiterOptions.AutoReplenishment = true;
    });

    options.AddFixedWindowLimiter("order-post", limiterOptions =>
    {
        limiterOptions.PermitLimit = performanceOptions.OrderPostRateLimitPerMinute;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueLimit = 0;
        limiterOptions.AutoReplenishment = true;
    });

    options.AddFixedWindowLimiter("imports", limiterOptions =>
    {
        limiterOptions.PermitLimit = performanceOptions.ImportRateLimitPerMinute;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueLimit = 0;
        limiterOptions.AutoReplenishment = true;
    });
});

builder.Services.AddDbContextPool<AppDbContext>((serviceProvider, options) =>
{
    ConfigureDatabase(options, builder.Environment, databaseOptions);
}, poolSize: performanceOptions.DbContextPoolSize);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/Login";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = hostingBehaviorOptions.SecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.None;
        options.Cookie.Name = "PedidosBodegas.Auth";
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });

builder.Services.AddAuthorization();
builder.Services.AddScoped<IOrderEmailNotificationService, OrderEmailNotificationService>();
builder.Services.AddScoped<IActiveCatalogService, ActiveCatalogService>();
builder.Services.AddSingleton<IBackgroundOrderNotificationQueue, BackgroundOrderNotificationQueue>();
builder.Services.AddHostedService<QueuedOrderNotificationWorker>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DbInitializer.InitializeAsync(db);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    if (hostingBehaviorOptions.EnforceHttps)
    {
        app.UseHsts();
    }
}
else
{
    app.UseDeveloperExceptionPage();
}

if (hostingBehaviorOptions.EnableSwagger || app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Pedidos Bodegas API v1");
        options.RoutePrefix = "swagger";
    });
}

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["X-Permitted-Cross-Domain-Policies"] = "none";
    await next();
});

if (hostingBehaviorOptions.EnforceHttps)
{
    app.UseHttpsRedirection();
}

app.UseResponseCompression();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();

app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        string.Equals(context.User.FindFirst("MustChangePassword")?.Value, "true", StringComparison.OrdinalIgnoreCase))
    {
        var path = context.Request.Path;
        var allowed = path.StartsWithSegments("/Account/ChangePassword")
            || path.StartsWithSegments("/Account/Logout")
            || path.StartsWithSegments("/api/auth/change-password")
            || path.StartsWithSegments("/api/auth/logout")
            || path.StartsWithSegments("/swagger")
            || path.StartsWithSegments("/lib")
            || path.StartsWithSegments("/css")
            || path.StartsWithSegments("/js")
            || path.StartsWithSegments("/images")
            || Path.HasExtension(path);

        if (!allowed)
        {
            if (path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new { message = "Debes cambiar tu contraseña antes de usar la API.", mustChangePassword = true });
                return;
            }

            context.Response.Redirect("/Account/ChangePassword");
            return;
        }
    }

    await next();
});

app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

static void ConfigureDatabase(DbContextOptionsBuilder options, IWebHostEnvironment environment, DatabaseOptions databaseOptions)
{
    var provider = (databaseOptions.Provider ?? "Sqlite").Trim().ToLowerInvariant();

    if (provider == "sqlserver")
    {
        if (string.IsNullOrWhiteSpace(databaseOptions.SqlServerConnection))
            throw new InvalidOperationException("Configura Database:SqlServerConnection para usar SQL Server.");

        options.UseSqlServer(databaseOptions.SqlServerConnection, sql =>
        {
            sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
            sql.CommandTimeout(60);
        });
        return;
    }

    if (provider == "mariadb" || provider == "mysql")
    {
        if (string.IsNullOrWhiteSpace(databaseOptions.MariaDbConnection))
            throw new InvalidOperationException("Configura Database:MariaDbConnection para usar MariaDB.");

        var serverVersion = ServerVersion.AutoDetect(databaseOptions.MariaDbConnection);
        options.UseMySql(databaseOptions.MariaDbConnection, serverVersion, mysql =>
        {
            mysql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(10), null);
            mysql.CommandTimeout(60);
            mysql.SchemaBehavior(MySqlSchemaBehavior.Ignore);
        });
        return;
    }

    var sqlitePath = databaseOptions.SqlitePath;
    if (!Path.IsPathRooted(sqlitePath))
        sqlitePath = Path.Combine(environment.ContentRootPath, sqlitePath);

    var folder = Path.GetDirectoryName(sqlitePath);
    if (!string.IsNullOrWhiteSpace(folder))
        Directory.CreateDirectory(folder);

    options.UseSqlite($"Data Source={sqlitePath};Cache=Shared;Pooling=True;Foreign Keys=True");
}
