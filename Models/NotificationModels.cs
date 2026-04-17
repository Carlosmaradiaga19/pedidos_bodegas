namespace PedidosBodegasNetFull.Models;

public class SmtpNotificationOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public bool UseSsl { get; set; }
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromName { get; set; } = "Sistema de pedidos";
    public string FromEmail { get; set; } = "";
    public string NotificationToEmail { get; set; } = "";
    public bool IncludeCentralNotification { get; set; } = true;
    public bool IncludeAssignedUserNotifications { get; set; } = true;
}

public class NotificationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";

    public static NotificationResult Ok(string message = "") => new() { Success = true, Message = message };
    public static NotificationResult Fail(string message) => new() { Success = false, Message = message };
}

public sealed class NotificationRecipient
{
    public string Email { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Rol { get; init; } = "";
}

public sealed class QueuedOrderNotification
{
    public int OrderId { get; init; }
    public string BodegaEmail { get; init; } = "";
}
