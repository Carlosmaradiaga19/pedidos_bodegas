using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public class OrderNotificationDispatcher : IOrderNotificationDispatcher
{
    private readonly AppDbContext _db;
    private readonly IOrderEmailNotificationService _emailService;
    private readonly SmtpNotificationOptions _options;

    public OrderNotificationDispatcher(AppDbContext db, IOrderEmailNotificationService emailService, IOptions<SmtpNotificationOptions> options)
    {
        _db = db;
        _emailService = emailService;
        _options = options.Value;
    }

    public async Task<NotificationResult> NotifyOrderReceivedAsync(int orderId, string bodegaEmail, CancellationToken cancellationToken = default)
    {
        var order = await _db.Orders
            .AsNoTracking()
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);

        if (order == null)
            return NotificationResult.Fail($"No se encontró el pedido {orderId} para notificar.");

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
            var assignedRecipients = await _db.UserBodegaAssignments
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
                .ToListAsync(cancellationToken);

            recipients.AddRange(assignedRecipients);
        }

        recipients = recipients
            .Where(x => !string.IsNullOrWhiteSpace(x.Email))
            .GroupBy(x => x.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (recipients.Count == 0)
            return NotificationResult.Fail($"No hay destinatarios configurados para la bodega {order.Bodega}.");

        return await _emailService.SendOrderReceivedAsync(order, bodegaEmail, recipients, cancellationToken);
    }
}
