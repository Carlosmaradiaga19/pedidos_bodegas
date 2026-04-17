using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public interface IBackgroundOrderNotificationQueue
{
    ValueTask QueueAsync(QueuedOrderNotification job, CancellationToken cancellationToken = default);
    ValueTask<QueuedOrderNotification> DequeueAsync(CancellationToken cancellationToken);
}
