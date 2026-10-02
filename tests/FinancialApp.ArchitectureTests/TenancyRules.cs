using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace FinancialApp.ArchitectureTests;

/// <summary>
/// Regras de isolamento verificadas no modelo do EF Core (sem banco): nenhuma entidade de workspace sem filtro de
/// tenant e nenhuma referência entre entidades de workspace sem <c>WorkspaceId</c> na chave (ADR-006, FIN-103).
/// </summary>
public sealed class TenancyRules
{
    private static readonly Lazy<IModel> Model = new(() =>
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.ConfigureAppDbContext("Host=localhost;Database=model-only").UseIdentitySchemaOptions();
        using var context = new AppDbContext(builder.Options, new TenantContext());
        return context.Model;
    });

    private static IEnumerable<IEntityType> WorkspaceOwned =>
        Model.Value.GetEntityTypes().Where(t => typeof(IWorkspaceOwned).IsAssignableFrom(t.ClrType));

    [Fact]
    public void There_are_workspace_owned_entities_to_check() => WorkspaceOwned.ShouldNotBeEmpty();

    [Fact]
    public void Every_workspace_owned_entity_has_the_tenant_query_filter()
    {
        var missing = WorkspaceOwned
            .Where(t => !t.GetDeclaredQueryFilters().Any(f => f.Key == QueryFilters.Tenant))
            .Select(t => t.ClrType.Name)
            .ToList();

        missing.ShouldBeEmpty("Entidades sem filtro de tenant: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_workspace_owned_entity_has_an_indexed_workspace_id()
    {
        var missing = WorkspaceOwned
            .Where(t => !t.GetIndexes().Any(i => i.Properties[0].Name == nameof(IWorkspaceOwned.WorkspaceId)))
            .Select(t => t.ClrType.Name)
            .ToList();

        missing.ShouldBeEmpty("WorkspaceId sem índice: " + string.Join(", ", missing));
    }

    [Fact]
    public void References_between_workspace_owned_entities_include_workspace_id()
    {
        var violations = WorkspaceOwned
            .SelectMany(t => t.GetForeignKeys())
            .Where(fk => typeof(IWorkspaceOwned).IsAssignableFrom(fk.PrincipalEntityType.ClrType))
            .Where(fk => fk.Properties.All(p => p.Name != nameof(IWorkspaceOwned.WorkspaceId)))
            .Select(fk => $"{fk.DeclaringEntityType.ClrType.Name} → {fk.PrincipalEntityType.ClrType.Name}")
            .ToList();

        violations.ShouldBeEmpty(
            "FK entre entidades de workspace precisa ser composta (workspace_id, id), impedindo referência cruzada no banco: "
            + string.Join("; ", violations));
    }
}
