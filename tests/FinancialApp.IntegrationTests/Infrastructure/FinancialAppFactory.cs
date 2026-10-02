using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>Sobe a aplicação real em memória apontando para o PostgreSQL do <see cref="PostgresFixture"/>.</summary>
public sealed class FinancialAppFactory(PostgresFixture db) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", db.ConnectionString);
    }
}
