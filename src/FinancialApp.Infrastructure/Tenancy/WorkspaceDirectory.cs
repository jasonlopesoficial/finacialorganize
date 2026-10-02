using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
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
               select new WorkspaceMembership(workspace.Id, workspace.Name, workspace.Type, member.Role))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public async Task<WorkspaceRole?> GetRoleAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken) =>
        await db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter)
            .Where(m => m.WorkspaceId == workspaceId && m.UserId == userId && m.Status == MemberStatus.Active)
            .Select(m => (WorkspaceRole?)m.Role)
            .SingleOrDefaultAsync(cancellationToken);

    public Task<Invitation?> FindInvitationByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        db.Set<Invitation>().IgnoreQueryFilters(TenantFilter)
            .SingleOrDefaultAsync(i => i.TokenHash == tokenHash, cancellationToken);
}
