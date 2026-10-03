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

        var mine = db.Set<Notification>().AsNoTracking().Where(n => n.UserId == userId);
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
        await db.Set<Notification>().Where(n => n.UserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, now), cancellationToken);
        return Result.Success();
    }
}
