using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Auditing;
using FinancialApp.Infrastructure.Outbox;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Persistence;

/// <summary>
/// Contexto único do MVP (docs/09-database-design.md §2). Toda entidade <c>IWorkspaceOwned</c> recebe o filtro
/// nomeado <see cref="QueryFilters.Tenant"/>; toda <c>ISoftDeletable</c>, o filtro <see cref="QueryFilters.SoftDelete"/>.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>
    /// Workspace usado pelo filtro de tenant. Sem workspace resolvido vale <see cref="Guid.Empty"/>, que não casa
    /// com nenhuma linha (fail closed). Lido a cada consulta: o EF parametriza membros do contexto em filtros.
    /// </summary>
    internal Guid CurrentWorkspaceId => tenant.HasWorkspace ? tenant.WorkspaceId : Guid.Empty;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Dinheiro: numeric(19,4). Taxas sobrescrevem para numeric(12,8) na configuração da entidade.
        configurationBuilder.Properties<decimal>().HavePrecision(19, 4);
        // Enums persistidos como texto (legíveis e estáveis a reordenação), com CHECK por configuração.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys", Schemas.Infra);
        modelBuilder.ApplyCrossCuttingConventions(this);
    }
}
