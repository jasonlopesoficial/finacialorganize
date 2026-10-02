using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>
/// Sobe a aplicação real em memória apontando para o PostgreSQL do <see cref="PostgresFixture"/>. Jobs ficam
/// desligados por padrão para o worker do outbox não competir com testes que manipulam o outbox diretamente.
/// </summary>
public sealed class FinancialAppFactory(PostgresFixture db, bool enableJobs = false) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", db.ConnectionString);
        builder.UseSetting("Jobs:Enabled", enableJobs ? "true" : "false");
    }
}
