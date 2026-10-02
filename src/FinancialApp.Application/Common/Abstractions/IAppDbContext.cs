using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Common.Abstractions;

/// <summary>
/// Porta de persistência dos casos de uso (ADR-005): LINQ do EF Core sem depender do provedor. Filtros de tenant e
/// exclusão lógica já estão aplicados; a implementação é o <c>AppDbContext</c>.
/// </summary>
public interface IAppDbContext
{
    DbSet<TEntity> Set<TEntity>()
        where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
