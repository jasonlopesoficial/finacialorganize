using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Auditing;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Outbox;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Persistence;

/// <summary>
/// Contexto único do MVP (docs/09-database-design.md §2), incluindo o ASP.NET Core Identity no schema <c>identity</c>.
/// A sobrecarga genérica completa é necessária para chaves Guid com passkeys (schema v3). Toda entidade
/// <c>IWorkspaceOwned</c> recebe o filtro nomeado <see cref="QueryFilters.Tenant"/>; toda <c>ISoftDeletable</c>, o filtro <see cref="QueryFilters.SoftDelete"/>.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : IdentityDbContext<
        ApplicationUser,
        IdentityRole<Guid>,
        Guid,
        IdentityUserClaim<Guid>,
        IdentityUserRole<Guid>,
        IdentityUserLogin<Guid>,
        IdentityRoleClaim<Guid>,
        IdentityUserToken<Guid>,
        IdentityUserPasskey<Guid>>(options), IDataProtectionKeyContext, IAppDbContext, FinancialApp.Application.Common.Messaging.IUnitOfWorkReset
{
    /// <summary>Descarta entidades rastreadas (início de cada caso de uso; ver <c>ScopedExecutionGate</c>).</summary>
    public void Reset() => ChangeTracker.Clear();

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
        // A versão do schema do Identity vem de IdentityOptions no provedor de serviços da aplicação
        // (IdentitySchema.Configure). Sem elas o Identity cairia na v1 (sem passkeys) e divergiria das migrations.
        base.OnModelCreating(modelBuilder);
        modelBuilder.ConfigureIdentitySchema();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        modelBuilder.Entity<DataProtectionKey>().ToTable("data_protection_keys", Schemas.Infra);
        modelBuilder.ApplyCrossCuttingConventions(this);
    }
}
