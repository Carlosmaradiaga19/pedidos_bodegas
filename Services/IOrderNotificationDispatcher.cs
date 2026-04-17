using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public interface IOrderNotificationDispatcher
{
    Task<NotificationResult> NotifyOrderReceivedAsync(int orderId, string bodegaEmail, CancellationToken cancellationToken = default);
}
