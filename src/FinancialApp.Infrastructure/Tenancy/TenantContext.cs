using FinancialApp.Application.Common.Abstractions;

namespace FinancialApp.Infrastructure.Tenancy;

/// <summary>
/// Contexto de tenant por escopo (requisição, circuito Blazor ou execução de job). Só pode ser definido uma vez
/// por escopo. A validação de associação do usuário ao workspace é feita por quem o define (Fase F2).
/// </summary>
public sealed class TenantContext : ITenantContext
{
    private Guid? _workspaceId;

    public bool HasWorkspace => _workspaceId.HasValue;

    public Guid WorkspaceId => _workspaceId
        ?? throw new InvalidOperationException("Nenhum workspace resolvido neste escopo.");

    public void Set(Guid workspaceId)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("Workspace inválido.", nameof(workspaceId));
        }

        if (_workspaceId.HasValue && _workspaceId != workspaceId)
        {
            throw new InvalidOperationException("O workspace deste escopo já foi definido e não pode ser trocado.");
        }

        _workspaceId = workspaceId;
    }
}

/// <summary>Usuário de sistema (jobs, migrations). A Web substitui por uma implementação baseada no ClaimsPrincipal.</summary>
public sealed class SystemCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => false;

    public Guid? UserId => null;
}
