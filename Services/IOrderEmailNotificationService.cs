using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public interface IOrderEmailNotificationService
{
    Task<NotificationResult> SendOrderReceivedAsync(Order order, string bodegaEmail, IReadOnlyCollection<NotificationRecipient> recipients, CancellationToken cancellationToken = default);
}
