using FinancialApp.Application.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Web.Tenancy;

/// <summary>Workspace atual do escopo (requisição ou circuito) para a UI: nome, tipo, papel e demais associações.</summary>
public sealed class CurrentWorkspace
{
    public WorkspaceMembership? Current { get; internal set; }

    public IReadOnlyList<WorkspaceMembership> All { get; internal set; } = [];
}

/// <summary>
/// Resolve o workspace atual (FIN-012, ADR-006): preferência salva (<see cref="ApplicationUser.LastWorkspaceId"/>)
/// se o usuário ainda for membro ativo; senão, o primeiro em que participa. Define o <see cref="TenantContext"/>.
/// </summary>
public sealed class WorkspaceSelector(
    IWorkspaceDirectory directory,
    UserManager<ApplicationUser> users,
    TenantContext tenant,
    CurrentWorkspace current)
{
    public async Task ResolveAsync(Guid userId, CancellationToken ct)
    {
        if (tenant.HasWorkspace)
        {
            return;
        }

        var memberships = await directory.GetMembershipsAsync(userId, ct);
        current.All = memberships;
        if (memberships.Count == 0)
        {
            return;
        }

        var user = await users.FindByIdAsync(userId.ToString());
        var selected = memberships.FirstOrDefault(m => m.WorkspaceId == user?.LastWorkspaceId) ?? memberships[0];
        tenant.Set(selected.WorkspaceId);
        current.Current = selected;
    }

    /// <summary>Troca a preferência; só aceita workspace em que o usuário é membro ativo. A UI recarrega a página.</summary>
    public async Task<bool> SwitchAsync(Guid userId, Guid workspaceId, CancellationToken ct)
    {
        if (await directory.GetRoleAsync(workspaceId, userId, ct) is null)
        {
            return false;
        }

        await RememberAsync(userId, workspaceId);
        return true;
    }

    public async Task RememberAsync(Guid userId, Guid workspaceId)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not null && user.LastWorkspaceId != workspaceId)
        {
            user.LastWorkspaceId = workspaceId;
            await users.UpdateAsync(user);
        }
    }
}
