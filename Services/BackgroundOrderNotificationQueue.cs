using System.Threading.Channels;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public class BackgroundOrderNotificationQueue : IBackgroundOrderNotificationQueue
{
    private readonly Channel<QueuedOrderNotification> _channel = Channel.CreateUnbounded<QueuedOrderNotification>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false
    });

    public ValueTask QueueAsync(QueuedOrderNotification job, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(job, cancellationToken);

    public ValueTask<QueuedOrderNotification> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);
}
