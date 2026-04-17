using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Services;

public class OrderEmailNotificationService : IOrderEmailNotificationService
{
    private sealed class ProviderEmailTotal
    {
        public string Proveedor { get; init; } = "";
        public int Cantidad { get; init; }
        public decimal Total { get; init; }
    }

    private readonly SmtpNotificationOptions _options;
    private readonly ILogger<OrderEmailNotificationService> _logger;

    public OrderEmailNotificationService(IOptions<SmtpNotificationOptions> options, ILogger<OrderEmailNotificationService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task<NotificationResult> SendOrderReceivedAsync(Order order, string bodegaEmail, IReadOnlyCollection<NotificationRecipient> recipients, CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
            return NotificationResult.Fail("Las notificaciones por correo están desactivadas.");

        if (string.IsNullOrWhiteSpace(_options.Host) || string.IsNullOrWhiteSpace(_options.FromEmail))
            return NotificationResult.Fail("Falta configurar Host o FromEmail en appsettings.json.");

        var validRecipients = (recipients ?? Array.Empty<NotificationRecipient>())
            .Where(x => !string.IsNullOrWhiteSpace(x.Email))
            .GroupBy(x => x.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (validRecipients.Count == 0)
            return NotificationResult.Fail("No hay destinatarios configurados para la bodega del pedido.");

        try
        {
            var providerTotals = order.Items
                .GroupBy(x => string.IsNullOrWhiteSpace(x.Proveedor) ? "Sin proveedor" : x.Proveedor)
                .Select(g => new ProviderEmailTotal
                {
                    Proveedor = g.Key,
                    Cantidad = g.Sum(x => x.Cantidad),
                    Total = g.Sum(x => x.Cantidad * x.PrecioCosto)
                })
                .OrderByDescending(x => x.Total)
                .ToList();

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(_options.FromName, _options.FromEmail));
            foreach (var recipient in validRecipients)
                message.To.Add(new MailboxAddress(recipient.Nombre ?? "", recipient.Email));
            if (!string.IsNullOrWhiteSpace(bodegaEmail))
                message.ReplyTo.Add(MailboxAddress.Parse(bodegaEmail));

            message.Subject = $"Nuevo pedido recibido - {order.Bodega} - Pedido #{order.Id}";

            var html = BuildHtml(order, bodegaEmail, providerTotals, validRecipients);
            var text = BuildText(order, bodegaEmail, providerTotals, validRecipients);
            message.Body = new BodyBuilder { HtmlBody = html, TextBody = text }.ToMessageBody();

            using var client = new SmtpClient();
            var secure = _options.UseSsl
                ? SecureSocketOptions.SslOnConnect
                : (_options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto);

            await client.ConnectAsync(_options.Host, _options.Port, secure, cancellationToken);
            if (!string.IsNullOrWhiteSpace(_options.Username))
                await client.AuthenticateAsync(_options.Username, _options.Password, cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            return NotificationResult.Ok("Correo enviado correctamente.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo enviar el correo del pedido #{OrderId}", order.Id);
            return NotificationResult.Fail(ex.GetBaseException().Message);
        }
    }

    private static string BuildHtml(Order order, string bodegaEmail, List<ProviderEmailTotal> providerTotals, IReadOnlyCollection<NotificationRecipient> recipients)
    {
        var rows = string.Join("", order.Items.Select(i => $"<tr><td style='padding:6px;border:1px solid #ddd'>{System.Net.WebUtility.HtmlEncode(i.Codigo)}</td><td style='padding:6px;border:1px solid #ddd'>{System.Net.WebUtility.HtmlEncode(i.Producto)}</td><td style='padding:6px;border:1px solid #ddd'>{System.Net.WebUtility.HtmlEncode(i.Proveedor)}</td><td style='padding:6px;border:1px solid #ddd;text-align:right'>{i.Cantidad}</td><td style='padding:6px;border:1px solid #ddd;text-align:right'>L {i.PrecioCosto:N2}</td><td style='padding:6px;border:1px solid #ddd;text-align:right'>L {(i.Cantidad * i.PrecioCosto):N2}</td></tr>"));
        var providers = string.Join("", providerTotals.Select(p => $"<tr><td style='padding:6px;border:1px solid #ddd'>{System.Net.WebUtility.HtmlEncode(p.Proveedor)}</td><td style='padding:6px;border:1px solid #ddd;text-align:right'>{p.Cantidad}</td><td style='padding:6px;border:1px solid #ddd;text-align:right'>L {p.Total:N2}</td></tr>"));
        return $@"<div style='font-family:Arial,sans-serif'>
<h2>Nuevo pedido recibido</h2>
<p><strong>Pedido:</strong> #{order.Id}<br><strong>Bodega:</strong> {System.Net.WebUtility.HtmlEncode(order.Bodega)}<br><strong>Fecha:</strong> {order.FechaSolicitud:yyyy-MM-dd}<br><strong>Prioridad:</strong> {System.Net.WebUtility.HtmlEncode(order.Prioridad)}<br><strong>Correo bodega:</strong> {System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(bodegaEmail) ? "No configurado" : bodegaEmail)}<br><strong>Destinatarios:</strong> {System.Net.WebUtility.HtmlEncode(string.Join(", ", recipients.Select(r => string.IsNullOrWhiteSpace(r.Nombre) ? r.Email : $"{r.Nombre} <{r.Email}>")))}</p>
<p><strong>Observaciones:</strong> {System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(order.Observaciones) ? "Sin observaciones" : order.Observaciones)}</p>
<h3>Detalle del pedido</h3>
<table style='border-collapse:collapse;width:100%'><thead><tr><th style='padding:6px;border:1px solid #ddd'>Código</th><th style='padding:6px;border:1px solid #ddd'>Producto</th><th style='padding:6px;border:1px solid #ddd'>Proveedor</th><th style='padding:6px;border:1px solid #ddd'>Cantidad</th><th style='padding:6px;border:1px solid #ddd'>Costo</th><th style='padding:6px;border:1px solid #ddd'>Subtotal</th></tr></thead><tbody>{rows}</tbody></table>
<h3>Totales por proveedor</h3>
<table style='border-collapse:collapse;width:100%'><thead><tr><th style='padding:6px;border:1px solid #ddd'>Proveedor</th><th style='padding:6px;border:1px solid #ddd'>Unidades</th><th style='padding:6px;border:1px solid #ddd'>Total</th></tr></thead><tbody>{providers}</tbody></table>
<p><strong>Total general:</strong> L {order.Items.Sum(x => x.Cantidad * x.PrecioCosto):N2}</p>
</div>";
    }

    private static string BuildText(Order order, string bodegaEmail, List<ProviderEmailTotal> providerTotals, IReadOnlyCollection<NotificationRecipient> recipients)
    {
        var lineas = order.Items.Select(i => $"- {i.Codigo} | {i.Producto} | {i.Proveedor} | Cant: {i.Cantidad} | Costo: L {i.PrecioCosto:N2} | Subtotal: L {(i.Cantidad * i.PrecioCosto):N2}");
        var proveedores = providerTotals.Select(p => $"- {p.Proveedor}: {p.Cantidad} unidades | L {p.Total:N2}");
        return $"Nuevo pedido recibido\nPedido #{order.Id}\nBodega: {order.Bodega}\nFecha: {order.FechaSolicitud:yyyy-MM-dd}\nPrioridad: {order.Prioridad}\nCorreo bodega: {(string.IsNullOrWhiteSpace(bodegaEmail) ? "No configurado" : bodegaEmail)}\nObservaciones: {(string.IsNullOrWhiteSpace(order.Observaciones) ? "Sin observaciones" : order.Observaciones)}\n\nDetalle:\n{string.Join("\n", lineas)}\n\nTotales por proveedor:\n{string.Join("\n", proveedores)}\n\nTotal general: L {order.Items.Sum(x => x.Cantidad * x.PrecioCosto):N2}";
    }
}
