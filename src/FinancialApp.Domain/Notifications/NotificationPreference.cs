using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Notifications;

public enum NotificationChannel
{
    InApp,
    Email,
}

/// <summary>
/// Escolha da pessoa para um tipo de aviso num canal (FIN-080, docs/09 <c>notifications.notification_preferences</c>).
/// Vale para todos os espaços dela. Sem registro, vale o padrão do catálogo.
/// </summary>
public sealed class NotificationPreference : Entity
{
    public const int TypeMaxLength = 60;

    private NotificationPreference()
    {
    }

    public Guid UserId { get; private set; }

    public string NotificationType { get; private set; } = string.Empty;

    public NotificationChannel Channel { get; private set; }

    public bool Enabled { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static NotificationPreference Create(Guid userId, string type, NotificationChannel channel, bool enabled, DateTimeOffset now) => new()
    {
        UserId = Guard.NotEmpty(userId),
        NotificationType = Guard.NotNullOrWhiteSpace(type),
        Channel = channel,
        Enabled = enabled,
        UpdatedAt = now,
    };

    public void Set(bool enabled, DateTimeOffset now)
    {
        Enabled = enabled;
        UpdatedAt = now;
    }
}
