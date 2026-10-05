using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Application.Notifications;

/// <summary>Um tipo de aviso que a pessoa pode configurar, com os padrões de cada canal.</summary>
public sealed record NotificationKind(string Type, string Label, string Description, bool InAppDefault, bool EmailDefault);

/// <summary>Tipos configuráveis (FIN-080). Segurança da conta e cobrança são e-mails obrigatórios e não aparecem aqui.</summary>
public static class NotificationCatalog
{
    public const string BudgetThreshold = "BudgetThresholdReached";
    public const string FutureNegativeBalance = "FutureNegativeBalance";
    public const string BillsDue = "BillsDueTomorrow";
    public const string InvoiceClosing = "CardInvoiceClosing";

    public static readonly IReadOnlyList<NotificationKind> Kinds =
    [
        new(FutureNegativeBalance, "Saldo negativo previsto", "Quando a projeção dos próximos 30 dias mostra o saldo ficando negativo.", true, true),
        new(BillsDue, "Contas vencendo amanhã", "Um aviso por dia com as contas a pagar que vencem no dia seguinte.", true, true),
        new(InvoiceClosing, "Fatura fechando", "Dois dias antes do fechamento da fatura de cada cartão.", true, false),
        new(BudgetThreshold, "Limites do orçamento", "Quando uma categoria chega a 70%, 80%, 90% ou 100% do planejado.", true, false),
    ];

    public static NotificationKind? Find(string type) => Kinds.FirstOrDefault(k => k.Type == type);
}

/// <summary>Texto do e-mail de um aviso. O assunto nunca leva valores financeiros (FIN-081).</summary>
public sealed record AlertEmailContent(string Subject, string Heading, string Paragraph, string ActionText);

/// <summary>Um e-mail de alerta pronto para envio (destinatário, conteúdo e link relativo da tela).</summary>
public sealed record AlertEmail(string RecipientEmail, AlertEmailContent Content, string? Link);

/// <summary>Envio dos e-mails de alerta; a Web renderiza o modelo e usa o provedor de e-mail configurado.</summary>
public interface IAlertEmailNotifier
{
    Task SendAsync(AlertEmail email, CancellationToken cancellationToken);
}

/// <summary>
/// Entrega de avisos (FIN-079..081): uma notificação por (pessoa, chave), respeitando as preferências de cada canal.
/// Com o in-app desligado, o registro fica fora da central e só garante que o e-mail sai uma vez. O e-mail só vai para
/// endereço confirmado; falha de envio não derruba o aviso in-app (registrada em log, sem conteúdo).
/// </summary>
public sealed partial class NotificationDispatcher(IAppDbContext db, IUserAccountReader users, IAlertEmailNotifier email, ILogger<NotificationDispatcher> logger)
{
    /// <returns>Avisos criados (in-app ou só e-mail).</returns>
    public async Task<int> DispatchAsync(
        IReadOnlyCollection<Guid> userIds,
        Guid? workspaceId,
        string type,
        NotificationSeverity severity,
        string title,
        string body,
        string? link,
        string dedupKey,
        AlertEmailContent? emailContent,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return 0;
        }

        var kind = NotificationCatalog.Find(type);
        var already = await db.Set<Notification>().Where(n => n.DedupKey == dedupKey && userIds.Contains(n.UserId)).Select(n => n.UserId).ToListAsync(cancellationToken);
        var preferences = await db.Set<NotificationPreference>().AsNoTracking()
            .Where(p => p.NotificationType == type && userIds.Contains(p.UserId))
            .ToListAsync(cancellationToken);
        bool Wants(Guid userId, NotificationChannel channel, bool fallback) =>
            preferences.FirstOrDefault(p => p.UserId == userId && p.Channel == channel)?.Enabled ?? fallback;

        var toEmail = new List<Notification>();
        var created = 0;
        foreach (var userId in userIds.Except(already).Distinct())
        {
            var inApp = Wants(userId, NotificationChannel.InApp, kind?.InAppDefault ?? true);
            var mail = emailContent is not null && Wants(userId, NotificationChannel.Email, kind?.EmailDefault ?? false);
            if (!inApp && !mail)
            {
                continue;
            }

            var notification = Notification.Create(userId, workspaceId, type, severity, title, body, link, dedupKey, now, inApp);
            db.Set<Notification>().Add(notification);
            created++;
            if (mail)
            {
                toEmail.Add(notification);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (toEmail.Count == 0)
        {
            return created;
        }

        foreach (var notification in toEmail)
        {
            var account = await users.GetAsync(notification.UserId, cancellationToken);
            if (account is not { EmailConfirmed: true })
            {
                continue;
            }

            try
            {
                await email.SendAsync(new AlertEmail(account.Email, emailContent!, link), cancellationToken);
                notification.MarkEmailed(now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogEmailFailed(logger, ex, type, notification.Id);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return created;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao enviar o e-mail do aviso {Type} ({NotificationId}).")]
    private static partial void LogEmailFailed(ILogger logger, Exception exception, string type, Guid notificationId);
}
