using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FinancialApp.Infrastructure.Persistence;

/// <summary>
/// Usado apenas pelo <c>dotnet ef</c> para gerar migrations. Lê a conexão de <c>ConnectionStrings__Default</c>;
/// gerar migrations não exige banco acessível.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Database=financialapp;Username=financialapp";

        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.ConfigureAppDbContext(connectionString).UseIdentitySchemaOptions();
        return new AppDbContext(builder.Options, new TenantContext());
    }
}
