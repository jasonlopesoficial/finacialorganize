using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Auditing;
using FinancialApp.Infrastructure.Email;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Infrastructure.Persistence.Interceptors;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinancialApp.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Default";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionStringName} não configurada (variável ConnectionStrings__{ConnectionStringName}).");

        services.TryAddSingleton(TimeProvider.System);
        services.ConfigureIdentitySchemaVersion();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.TryAddScoped<ICurrentUser, SystemCurrentUser>();
        services.TryAddScoped<IRequestContext, EmptyRequestContext>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IUserAccountReader, UserAccountReader>();
        services.AddScoped<FinancialApp.Application.Workspaces.IWorkspaceDirectory, WorkspaceDirectory>();
        services.AddScoped<FinancialApp.Application.Workspaces.IWorkspaceScopeRunner, WorkspaceScopeRunner>();
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.TryAddScoped<IEmailSender, SmtpEmailSender>();

        services.AddScoped<AuditableAndSoftDeleteInterceptor>();
        services.AddScoped<TenantSaveChangesInterceptor>();

        services.TryAddSingleton(_ => new DomainEventTypeRegistry([typeof(Entity).Assembly]));
        services.AddScoped<DomainEventsToOutboxInterceptor>();
        services.AddScoped<OutboxProcessor>();
        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.SectionName));

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddOptions<FinancialApp.Application.Privacy.LegalDocumentsOptions>()
            .Bind(configuration.GetSection(FinancialApp.Application.Privacy.LegalDocumentsOptions.SectionName));

        services.AddDbContext<AppDbContext>((sp, options) => options.ConfigureAppDbContext(connectionString)
            // Ordem importa: exclusão lógica converte Deleted → Modified antes da verificação de tenant.
            .AddInterceptors(
                sp.GetRequiredService<AuditableAndSoftDeleteInterceptor>(),
                sp.GetRequiredService<TenantSaveChangesInterceptor>(),
                sp.GetRequiredService<DomainEventsToOutboxInterceptor>()));

        return services;
    }

    internal static DbContextOptionsBuilder ConfigureAppDbContext(this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable("__ef_migrations_history", Schemas.Infra)
                .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention();
}
