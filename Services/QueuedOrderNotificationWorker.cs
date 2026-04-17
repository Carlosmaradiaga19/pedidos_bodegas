using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public class QueuedOrderNotificationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IBackgroundOrderNotificationQueue _queue;
    private readonly ILogger<QueuedOrderNotificationWorker> _logger;
    private readonly SmtpNotificationOptions _options;

    public QueuedOrderNotificationWorker(
        IServiceScopeFactory scopeFactory,
        IBackgroundOrderNotificationQueue queue,
        IOptions<SmtpNotificationOptions> options,
        ILogger<QueuedOrderNotificationWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _queue = queue;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var job = await _queue.DequeueAsync(stoppingToken);
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var emailService = scope.ServiceProvider.GetRequiredService<IOrderEmailNotificationService>();

                var order = await db.Orders
                    .AsNoTracking()
                    .Include(x => x.Items)
                    .FirstOrDefaultAsync(x => x.Id == job.OrderId, stoppingToken);

                if (order == null)
                {
                    _logger.LogWarning("No se encontró el pedido {OrderId} para notificación de correo.", job.OrderId);
                    continue;
                }

                var recipients = new List<NotificationRecipient>();

                if (_options.IncludeCentralNotification && !string.IsNullOrWhiteSpace(_options.NotificationToEmail))
                {
                    recipients.Add(new NotificationRecipient
                    {
                        Email = _options.NotificationToEmail.Trim(),
                        Nombre = string.IsNullOrWhiteSpace(_options.FromName) ? "Notificación central" : _options.FromName,
                        Rol = "central"
                    });
                }

                if (_options.IncludeAssignedUserNotifications)
                {
                    var assignedRecipients = await db.UserBodegaAssignments
                        .AsNoTracking()
                        .Include(x => x.User)
                        .Include(x => x.Bodega)
                        .Where(x => x.Bodega != null && x.Bodega.Activa && x.Bodega.Nombre == order.Bodega)
                        .Where(x => x.User != null && (x.User.Rol == "supervisor" || x.User.Rol == "comprador"))
                        .Where(x => x.User != null && x.User.Email != null && x.User.Email != "")
                        .Select(x => new NotificationRecipient
                        {
                            Email = x.User!.Email,
                            Nombre = x.User!.Nombre,
                            Rol = x.User!.Rol
                        })
                        .ToListAsync(stoppingToken);

                    recipients.AddRange(assignedRecipients);
                }

                recipients = recipients
                    .Where(x => !string.IsNullOrWhiteSpace(x.Email))
                    .GroupBy(x => x.Email.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                if (recipients.Count == 0)
                {
                    _logger.LogInformation("Pedido {OrderId} sin destinatarios configurados para la bodega {Bodega}.", order.Id, order.Bodega);
                    continue;
                }

                var result = await emailService.SendOrderReceivedAsync(order, job.BodegaEmail, recipients, stoppingToken);
                if (!result.Success)
                {
                    _logger.LogWarning("No se pudo enviar la notificación del pedido {OrderId}: {Message}", job.OrderId, result.Message);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo el worker de notificaciones de pedidos.");
                await Task.Delay(1500, stoppingToken);
            }
        }
    }
}
