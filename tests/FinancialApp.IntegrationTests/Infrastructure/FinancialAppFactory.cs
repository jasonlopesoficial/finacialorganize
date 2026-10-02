using FinancialApp.Application.Common.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>
/// Sobe a aplicação real em memória apontando para o PostgreSQL do <see cref="PostgresFixture"/>. Jobs ficam
/// desligados por padrão para o worker do outbox não competir com testes que manipulam o outbox diretamente.
/// </summary>
public sealed class FinancialAppFactory(
    PostgresFixture db,
    bool enableJobs = false,
    Action<IServiceCollection>? configureServices = null,
    IReadOnlyDictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    public CapturingEmailSender Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(Emails));
            configureServices?.Invoke(services);
        });
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", db.ConnectionString);
        builder.UseSetting("Jobs:Enabled", enableJobs ? "true" : "false");
        builder.UseSetting("App:PublicBaseUrl", "https://localhost/");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }
    }
}
