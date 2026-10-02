using System.Linq.Expressions;
using FinancialApp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Persistence;

internal static class CrossCuttingConventions
{
    private const string RowVersion = "RowVersion";

    /// <summary>
    /// Aplica a todas as entidades de domínio: concorrência otimista via <c>xmin</c>, filtro de tenant e filtro
    /// de exclusão lógica. Feito por convenção para que nenhuma entidade nova fique sem proteção (ADR-006).
    /// </summary>
    public static void ApplyCrossCuttingConventions(this ModelBuilder modelBuilder, AppDbContext context)
    {
        // Só entidades do domínio: chamar modelBuilder.Entity(...) em tipos de terceiros (ex.: Identity) reconfigura
        // mapeamentos deles (o JSON de passkeys do Identity v3 virava entidade sem chave).
        var domainTypes = modelBuilder.Model.GetEntityTypes()
            .Where(t => !t.IsOwned())
            .Select(t => t.ClrType)
            .Where(t => typeof(Entity).IsAssignableFrom(t)
                || typeof(IWorkspaceOwned).IsAssignableFrom(t)
                || typeof(ISoftDeletable).IsAssignableFrom(t))
            .ToList();

        foreach (var clrType in domainTypes)
        {
            var builder = modelBuilder.Entity(clrType);

            if (typeof(Entity).IsAssignableFrom(clrType))
            {
                // Ids são Guid v7 gerados na aplicação. Sem ValueGeneratedNever, o EF trata entidades novas
                // descobertas por navegação (ex.: membro adicionado ao Workspace) como existentes e emite UPDATE.
                builder.Property(nameof(Entity.Id)).ValueGeneratedNever();

                // Npgsql mapeia uint + IsRowVersion para a coluna de sistema xmin.
                builder.Property<uint>(RowVersion).IsRowVersion();
            }

            if (typeof(IWorkspaceOwned).IsAssignableFrom(clrType))
            {
                builder.HasQueryFilter(QueryFilters.Tenant, TenantFilter(clrType, context));
                builder.HasIndex(nameof(IWorkspaceOwned.WorkspaceId));
            }

            if (typeof(ISoftDeletable).IsAssignableFrom(clrType))
            {
                builder.HasQueryFilter(QueryFilters.SoftDelete, SoftDeleteFilter(clrType));
            }
        }
    }

    // e => e.WorkspaceId == context.CurrentWorkspaceId
    private static LambdaExpression TenantFilter(Type clrType, AppDbContext context)
    {
        var entity = Expression.Parameter(clrType, "e");
        var body = Expression.Equal(
            Expression.Property(entity, nameof(IWorkspaceOwned.WorkspaceId)),
            Expression.Property(Expression.Constant(context), nameof(AppDbContext.CurrentWorkspaceId)));
        return Expression.Lambda(body, entity);
    }

    // e => !e.IsDeleted
    private static LambdaExpression SoftDeleteFilter(Type clrType)
    {
        var entity = Expression.Parameter(clrType, "e");
        var body = Expression.Not(Expression.Property(entity, nameof(ISoftDeletable.IsDeleted)));
        return Expression.Lambda(body, entity);
    }
}
