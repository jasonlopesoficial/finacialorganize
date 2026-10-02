using FinancialApp.Infrastructure;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Infrastructure.Persistence.Interceptors;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(FinancialApp.IntegrationTests.Infrastructure.PostgresFixture))]

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>
/// PostgreSQL real em contêiner (mesma versão do docker-compose), criado uma vez por execução da suíte,
/// com todas as migrations aplicadas. <see cref="ResetAsync"/> limpa os dados entre testes sem recriar o schema.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Rótulo de projeto do Compose: o Docker Desktop agrupa os contêineres de teste em "financialapp-tests".
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
        .WithName($"financialapp-tests-db-{Guid.NewGuid():N}"[..32])
        .WithLabel("com.docker.compose.project", "financialapp-tests")
        .WithDatabase("financialapp_tests")
        .Build();

    private static readonly DomainEventTypeRegistry EventRegistry = new([typeof(FinancialApp.Domain.Common.Entity).Assembly]);

    private Respawner? _respawner;

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using (var context = CreateContext())
        {
            await context.Database.MigrateAsync();
        }

        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            TablesToIgnore = ["__ef_migrations_history"],
        });
    }

    /// <summary>Cria um contexto com o tenant informado (ou sem tenant) e os mesmos interceptors da aplicação.</summary>
    public AppDbContext CreateContext(Guid? workspaceId = null, TimeProvider? clock = null)
    {
        var tenant = new TenantContext();
        if (workspaceId is { } id)
        {
            tenant.Set(id);
        }

        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.ConfigureAppDbContext(ConnectionString)
            .UseIdentitySchemaOptions()
            .AddInterceptors(
                new AuditableAndSoftDeleteInterceptor(clock ?? TimeProvider.System, new SystemCurrentUser()),
                new TenantSaveChangesInterceptor(tenant),
                new DomainEventsToOutboxInterceptor(EventRegistry, clock ?? TimeProvider.System));

        return new AppDbContext(builder.Options, tenant);
    }

    public async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await _respawner!.ResetAsync(connection);
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
