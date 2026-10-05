using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Notifications;

public enum NotificationSeverity
{
    Info = 1,
    Low = 2,
    Medium = 3,
    High = 4,
}

/// <summary>
/// Notificação in-app de um usuário (docs/21 §3, FIN-079). Pertence à pessoa, não ao workspace (cada membro lê
/// as suas); o workspace é só contexto. <c>DedupKey</c> é único por usuário: o mesmo aviso nunca é criado duas vezes.
/// </summary>
public sealed class Notification : Entity
{
    public const int TitleMaxLength = 160;
    public const int BodyMaxLength = 500;

    private Notification()
    {
    }

    public Guid UserId { get; private set; }

    public Guid? WorkspaceId { get; private set; }

    public string Type { get; private set; } = string.Empty;

    public NotificationSeverity Severity { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    /// <summary>Caminho relativo da tela de ação (ex.: <c>orcamento?mes=2026-11</c>).</summary>
    public string? Link { get; private set; }

    public string DedupKey { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    /// <summary>Aparece na central. Falso quando a pessoa desligou o canal in-app e o registro só garante o e-mail único.</summary>
    public bool InApp { get; private set; } = true;

    /// <summary>Quando o e-mail deste aviso foi enviado (nulo: não enviado).</summary>
    public DateTimeOffset? EmailedAt { get; private set; }

    public bool IsRead => ReadAt is not null;

    public static Notification Create(Guid userId, Guid? workspaceId, string type, NotificationSeverity severity, string title, string body, string? link, string dedupKey, DateTimeOffset now, bool inApp = true) => new()
    {
        InApp = inApp,
        UserId = Guard.NotEmpty(userId),
        WorkspaceId = workspaceId,
        Type = Guard.NotNullOrWhiteSpace(type),
        Severity = severity,
        Title = Truncate(title, TitleMaxLength),
        Body = Truncate(body, BodyMaxLength),
        Link = link,
        DedupKey = Guard.NotNullOrWhiteSpace(dedupKey),
        CreatedAt = now,
    };

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;

    public void MarkEmailed(DateTimeOffset now) => EmailedAt ??= now;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
