using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Infrastructure.Identity;

/// <summary>
/// Versão do schema do Identity: fonte única. O <c>IdentityDbContext</c> lê a versão de <see cref="IdentityOptions"/>
/// no provedor de serviços da aplicação; sem ela cai na v1 (sem passkeys) e o modelo diverge das migrations.
/// </summary>
public static class IdentitySchema
{
    public static readonly Version Version = IdentitySchemaVersions.Version3;

    public static IServiceCollection ConfigureIdentitySchemaVersion(this IServiceCollection services) =>
        services.Configure<IdentityOptions>(o => o.Stores.SchemaVersion = Version);

    /// <summary>Para contextos criados fora da DI da aplicação (design-time do dotnet ef, testes).</summary>
    public static DbContextOptionsBuilder UseIdentitySchemaOptions(this DbContextOptionsBuilder options) =>
        options.UseApplicationServiceProvider(SchemaOnlyServices.Value);

    private static readonly Lazy<IServiceProvider> SchemaOnlyServices =
        new(() => new ServiceCollection().ConfigureIdentitySchemaVersion().BuildServiceProvider());
}
