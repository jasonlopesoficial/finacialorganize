using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Tenancy;

/// <summary>
/// Único código autorizado a ignorar o filtro de tenant (allowlist em <c>ForbiddenUsageTests</c>). Toda consulta
/// aqui é restrita pelo próprio usuário ou pelo hash do token — nunca devolve dados financeiros.
/// </summary>
internal sealed class WorkspaceDirectory(AppDbContext db) : IWorkspaceDirectory
{
    private static readonly string[] TenantFilter = [QueryFilters.Tenant];

    public async Task<IReadOnlyList<WorkspaceMembership>> GetMembershipsAsync(Guid userId, CancellationToken cancellationToken) =>
        await (from member in db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter)
               join workspace in db.Set<Workspace>() on member.WorkspaceId equals workspace.Id
               where member.UserId == userId
                     && member.Status == MemberStatus.Active
                     && workspace.Status != WorkspaceStatus.Deleted
               orderby workspace.Name
               select new WorkspaceMembership(workspace.Id, workspace.Name, workspace.Type, member.Role, workspace.Status, workspace.DeletionRequestedAt))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public async Task<WorkspaceRole?> GetRoleAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken) =>
        await db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter)
            .Where(m => m.WorkspaceId == workspaceId && m.UserId == userId && m.Status == MemberStatus.Active)
            .Select(m => (WorkspaceRole?)m.Role)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<WorkspaceStatus?> GetStatusAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        await db.Set<Workspace>().Where(w => w.Id == workspaceId).Select(w => (WorkspaceStatus?)w.Status).SingleOrDefaultAsync(cancellationToken);

    public Task<Invitation?> FindInvitationByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        db.Set<Invitation>().IgnoreQueryFilters(TenantFilter)
            .SingleOrDefaultAsync(i => i.TokenHash == tokenHash, cancellationToken);

    public async Task<IReadOnlyList<PendingInvitation>> GetPendingInvitationsForEmailAsync(string email, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var normalized = Invitation.NormalizeEmail(email);
        return await (from invitation in db.Set<Invitation>().IgnoreQueryFilters(TenantFilter)
                      join workspace in db.Set<Workspace>() on invitation.WorkspaceId equals workspace.Id
                      where invitation.Email == normalized && invitation.Status == InvitationStatus.Pending && invitation.ExpiresAt > now
                      orderby invitation.CreatedAt
                      select new PendingInvitation(invitation.Id, workspace.Id, workspace.Name, invitation.Role, invitation.ExpiresAt))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public Task<bool> IsActiveMemberByEmailAsync(Guid workspaceId, string email, CancellationToken cancellationToken)
    {
        var normalized = email.Trim().ToUpperInvariant();
        return (from member in db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter)
                join user in db.Users on member.UserId equals user.Id
                where member.WorkspaceId == workspaceId && member.Status == MemberStatus.Active && user.NormalizedEmail == normalized
                select member.Id).AnyAsync(cancellationToken);
    }

    public Task<string?> GetWorkspaceNameAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        db.Set<Workspace>().Where(w => w.Id == workspaceId).Select(w => w.Name).SingleOrDefaultAsync(cancellationToken);
}

/// <summary>Novo escopo de DI com o tenant definido (ver <see cref="IWorkspaceScopeRunner"/>).</summary>
internal sealed class WorkspaceScopeRunner(IServiceScopeFactory scopeFactory) : IWorkspaceScopeRunner
{
    public async Task<T> RunAsync<T>(Guid workspaceId, Func<IServiceProvider, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(workspaceId);
        cancellationToken.ThrowIfCancellationRequested();
        return await work(scope.ServiceProvider);
    }
}
