using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Workspaces;

/// <summary>FIN-011, BR-MEM-006: Owner gerencia todos; Admin só Member/Viewer; ninguém altera o próprio papel.</summary>
[RequiresPermission(Permission.MembersManage)]
public sealed record ChangeMemberRoleCommand(Guid MemberId, WorkspaceRole NewRole) : ICommand<Result>;

/// <summary>FIN-011, BR-MEM-005/007: remoção corta o acesso na próxima operação; registros do membro permanecem.</summary>
[RequiresPermission(Permission.MembersManage)]
public sealed record RemoveMemberCommand(Guid MemberId) : ICommand<Result>;

public sealed class MemberManagementHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<ChangeMemberRoleCommand, Result>, ICommandHandler<RemoveMemberCommand, Result>
{
    public async Task<Result> Handle(ChangeMemberRoleCommand command, CancellationToken cancellationToken)
    {
        var workspace = await LoadAsync(cancellationToken);
        var changed = workspace.ChangeRole(currentUser.UserId!.Value, command.MemberId, command.NewRole);
        if (changed.IsFailure)
        {
            return changed;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry(AuditActions.MemberRoleChanged, nameof(WorkspaceMember), command.MemberId, new Dictionary<string, string> { ["role"] = command.NewRole.ToString() }),
            cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(RemoveMemberCommand command, CancellationToken cancellationToken)
    {
        var workspace = await LoadAsync(cancellationToken);
        var removed = workspace.RemoveMember(currentUser.UserId!.Value, command.MemberId, clock.GetUtcNow());
        if (removed.IsFailure)
        {
            return removed;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.MemberRemoved, nameof(WorkspaceMember), command.MemberId), cancellationToken);
        return Result.Success();
    }

    private Task<Workspace> LoadAsync(CancellationToken cancellationToken) =>
        db.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
}
