using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Notifications;

public sealed record NotificationView(Guid Id, string Type, NotificationSeverity Severity, string Title, string Body, string? Link, DateTimeOffset CreatedAt, bool IsRead, string? WorkspaceName);

public sealed record NotificationsOverview(IReadOnlyList<NotificationView> Items, int UnreadCount);

/// <summary>
/// FIN-079: central do usuário logado (todas as suas notificações, de qualquer espaço). Não exige workspace:
/// cada pessoa só enxerga as próprias (filtro por usuário em toda consulta).
/// </summary>
public sealed record GetMyNotificationsQuery(int Take = 20) : IQuery<Result<NotificationsOverview>>;

public sealed record MarkNotificationReadCommand(Guid NotificationId) : ICommand<Result>;

public sealed record MarkAllNotificationsReadCommand : ICommand<Result>;

public sealed class NotificationHandlers(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock)
    : IQueryHandler<GetMyNotificationsQuery, Result<NotificationsOverview>>,
      ICommandHandler<MarkNotificationReadCommand, Result>,
      ICommandHandler<MarkAllNotificationsReadCommand, Result>
{
    private static readonly Error NotAuthenticated = Error.Unauthorized("Auth.Required", "Entre na sua conta para continuar.");

    public async Task<Result<NotificationsOverview>> Handle(GetMyNotificationsQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return NotAuthenticated;
        }

        var mine = db.Set<Notification>().AsNoTracking().Where(n => n.UserId == userId && n.InApp);
        var unread = await mine.CountAsync(n => n.ReadAt == null, cancellationToken);
        var items = await mine
            .OrderBy(n => n.ReadAt == null ? 0 : 1).ThenByDescending(n => n.CreatedAt)
            .Take(Math.Clamp(query.Take, 1, 100))
            .ToListAsync(cancellationToken);

        var workspaceIds = items.Where(n => n.WorkspaceId != null).Select(n => n.WorkspaceId!.Value).Distinct().ToList();
        var names = await db.Set<FinancialApp.Domain.Workspaces.Workspace>().AsNoTracking()
            .Where(w => workspaceIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);

        return new NotificationsOverview(
            [.. items.Select(n => new NotificationView(n.Id, n.Type, n.Severity, n.Title, n.Body, n.Link, n.CreatedAt, n.IsRead, n.WorkspaceId is { } w ? names.GetValueOrDefault(w) : null))],
            unread);
    }

    public async Task<Result> Handle(MarkNotificationReadCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return NotAuthenticated;
        }

        var notification = await db.Set<Notification>().SingleOrDefaultAsync(n => n.Id == command.NotificationId && n.UserId == userId, cancellationToken);
        if (notification is null)
        {
            return Error.NotFound("Notification.NotFound", "Notificação não encontrada.");
        }

        notification.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(MarkAllNotificationsReadCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return NotAuthenticated;
        }

        var now = clock.GetUtcNow();
        await db.Set<Notification>().Where(n => n.UserId == userId && n.InApp && n.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, now), cancellationToken);
        return Result.Success();
    }
}


// ---------- Preferências (FIN-080) ----------

public sealed record NotificationPreferenceView(string Type, string Label, string Description, bool InApp, bool Email);

/// <summary>Preferências da pessoa logada, para todos os espaços. E-mails de segurança e cobrança são sempre enviados.</summary>
public sealed record NotificationPreferencesView(IReadOnlyList<NotificationPreferenceView> Items, string? Email, bool EmailConfirmed);

public sealed record GetNotificationPreferencesQuery : IQuery<Result<NotificationPreferencesView>>;

public sealed record SetNotificationPreferenceCommand(string Type, NotificationChannel Channel, bool Enabled) : ICommand<Result>;

public sealed class NotificationPreferenceHandlers(IAppDbContext db, ICurrentUser currentUser, IUserAccountReader users, TimeProvider clock)
    : IQueryHandler<GetNotificationPreferencesQuery, Result<NotificationPreferencesView>>,
      ICommandHandler<SetNotificationPreferenceCommand, Result>
{
    private static readonly Error NotAuthenticated = Error.Unauthorized("Auth.Required", "Entre na sua conta para continuar.");
    private static readonly Error UnknownType = Error.Validation("Notification.UnknownType", "Tipo de aviso desconhecido.");

    public async Task<Result<NotificationPreferencesView>> Handle(GetNotificationPreferencesQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return NotAuthenticated;
        }

        var mine = await db.Set<NotificationPreference>().AsNoTracking().Where(p => p.UserId == userId).ToListAsync(cancellationToken);
        bool Get(string type, NotificationChannel channel, bool fallback) => mine.FirstOrDefault(p => p.NotificationType == type && p.Channel == channel)?.Enabled ?? fallback;
        var account = await users.GetAsync(userId, cancellationToken);
        return new NotificationPreferencesView(
            [.. NotificationCatalog.Kinds.Select(k => new NotificationPreferenceView(k.Type, k.Label, k.Description, Get(k.Type, NotificationChannel.InApp, k.InAppDefault), Get(k.Type, NotificationChannel.Email, k.EmailDefault)))],
            account?.Email,
            account?.EmailConfirmed ?? false);
    }

    public async Task<Result> Handle(SetNotificationPreferenceCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return NotAuthenticated;
        }

        if (NotificationCatalog.Find(command.Type) is null || !Enum.IsDefined(command.Channel))
        {
            return UnknownType;
        }

        var now = clock.GetUtcNow();
        var existing = await db.Set<NotificationPreference>().SingleOrDefaultAsync(p => p.UserId == userId && p.NotificationType == command.Type && p.Channel == command.Channel, cancellationToken);
        if (existing is null)
        {
            db.Set<NotificationPreference>().Add(NotificationPreference.Create(userId, command.Type, command.Channel, command.Enabled, now));
        }
        else
        {
            existing.Set(command.Enabled, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
