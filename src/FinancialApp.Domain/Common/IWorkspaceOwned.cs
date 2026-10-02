namespace FinancialApp.Domain.Common;

/// <summary>
/// Marca toda entidade financeira pertencente a um Workspace (tenant lógico).
/// Habilita o filtro global de tenant e a validação do interceptor de gravação (ADR-006).
/// </summary>
public interface IWorkspaceOwned
{
    Guid WorkspaceId { get; }
}
