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
        services.AddSingleton<FinancialApp.Application.Imports.IStatementReader, FinancialApp.Infrastructure.Imports.StatementReader>();
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.TryAddScoped<ICurrentUser, SystemCurrentUser>();
        services.TryAddScoped<IRequestContext, EmptyRequestContext>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IUserAccountReader, UserAccountReader>();
        services.AddPayments(configuration);
        services.AddScoped<FinancialApp.Application.Billing.IBillingDirectory, FinancialApp.Infrastructure.Billing.BillingDirectory>();
        services.AddScoped<FinancialApp.Application.Workspaces.IWorkspaceDirectory, WorkspaceDirectory>();
        services.AddScoped<FinancialApp.Application.Workspaces.IWorkspaceScopeRunner, WorkspaceScopeRunner>();
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.TryAddScoped<IEmailSender, SmtpEmailSender>();

        services.AddScoped<AuditableAndSoftDeleteInterceptor>();
        services.AddScoped<TenantSaveChangesInterceptor>();

        services.TryAddSingleton(_ => new DomainEventTypeRegistry([typeof(Entity).Assembly]));
        services.AddScoped<DomainEventsToOutboxInterceptor>();
        services.AddScoped<OutboxProcessor>();
        services.AddScoped<FinancialApp.Infrastructure.Billing.PaymentWebhookInbox>();
        services.AddScoped<FinancialApp.Infrastructure.Billing.PaymentEventProcessor>();
        services.AddOptions<FinancialApp.Infrastructure.Jobs.Billing.BillingOptions>()
            .Bind(configuration.GetSection(FinancialApp.Infrastructure.Jobs.Billing.BillingOptions.SectionName));
        services.AddScoped<FinancialApp.Infrastructure.Jobs.Billing.SubscriptionDailyCheckJob>();
        services.AddScoped<FinancialApp.Application.Recurring.IRecurringDirectory, FinancialApp.Infrastructure.Recurring.RecurringDirectory>();
        services.AddScoped<FinancialApp.Infrastructure.Jobs.Recurring.RecurringMaterializationJob>();
        services.AddScoped<FinancialApp.Infrastructure.Jobs.CashFlow.CashFlowAlertJob>();
        services.AddScoped<FinancialApp.Infrastructure.Jobs.Health.FinancialHealthSnapshotJob>();
        services.AddScoped<FinancialApp.Infrastructure.Jobs.Insights.InsightJob>();
        services.AddScoped<FinancialApp.Infrastructure.Jobs.Notifications.DueAlertJob>();
        services.AddScoped<FinancialApp.Infrastructure.Privacy.PersonalDataExporter>();
        services.AddScoped<FinancialApp.Infrastructure.Privacy.PrivacyService>();
        services.AddScoped<FinancialApp.Infrastructure.Privacy.WorkspaceDataPurger>();
        services.AddSingleton<FinancialApp.Application.Reports.Export.IReportFileWriter, FinancialApp.Infrastructure.Reports.CsvReportWriter>();
        services.AddSingleton<FinancialApp.Application.Reports.Export.IReportFileWriter, FinancialApp.Infrastructure.Reports.XlsxReportWriter>();
        services.AddSingleton<FinancialApp.Application.Reports.Export.IReportFileWriter, FinancialApp.Infrastructure.Reports.PdfReportWriter>();
        services.AddOptions<FinancialApp.Infrastructure.Attachments.AttachmentStorageOptions>()
            .Bind(configuration.GetSection(FinancialApp.Infrastructure.Attachments.AttachmentStorageOptions.SectionName));
        services.AddSingleton<FinancialApp.Application.Transactions.IAttachmentStorage, FinancialApp.Infrastructure.Attachments.LocalAttachmentStorage>();
        services.AddScoped<FinancialApp.Infrastructure.Privacy.AccountPurgeJob>();
        services.AddScoped<FinancialApp.Infrastructure.Privacy.WorkspacePurgeJob>();
        services.AddScoped<FinancialApp.Application.Common.Abstractions.IPasswordVerifier, FinancialApp.Infrastructure.Identity.PasswordVerifier>();
        services.AddMemoryCache();
        services.AddScoped<FinancialApp.Infrastructure.Admin.AdminDirectory>();
        services.AddScoped<FinancialApp.Infrastructure.Admin.FeatureFlagService>();
        services.AddScoped<FinancialApp.Application.Common.Abstractions.IFeatureFlags>(sp => sp.GetRequiredService<FinancialApp.Infrastructure.Admin.FeatureFlagService>());
        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.SectionName));

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<FinancialApp.Application.Common.Messaging.IUnitOfWorkReset>(sp => sp.GetRequiredService<AppDbContext>());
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

    /// <summary>
    /// Gateway por configuração (<c>Payments:Provider</c>). Só o Fake existe enquanto a decisão D1 estiver aberta:
    /// qualquer outro valor falha na inicialização em vez de cobrar de forma inesperada.
    /// </summary>
    private static void AddPayments(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Payments:Provider"] ?? "Fake";
        if (string.Equals(provider, "Stripe", StringComparison.OrdinalIgnoreCase))
        {
            var stripe = configuration.GetSection(FinancialApp.Infrastructure.Payments.Stripe.StripeOptions.SectionName)
                .Get<FinancialApp.Infrastructure.Payments.Stripe.StripeOptions>() ?? new();
            var missing = stripe.MissingSettings().ToList();
            if (missing.Count > 0)
            {
                // Falha na partida: nunca subir cobrando com configuração incompleta.
                throw new InvalidOperationException($"Payments:Provider=Stripe exige: {string.Join(", ", missing)} (variáveis Payments__Stripe__*).");
            }

            services.AddOptions<FinancialApp.Infrastructure.Payments.Stripe.StripeOptions>()
                .Bind(configuration.GetSection(FinancialApp.Infrastructure.Payments.Stripe.StripeOptions.SectionName));
            services.AddSingleton(_ => new Stripe.StripeClient(stripe.SecretKey));
            services.AddSingleton<FinancialApp.Infrastructure.Payments.Stripe.StripePaymentGateway>();
            services.AddSingleton<FinancialApp.Application.Billing.IPaymentGateway>(sp =>
                sp.GetRequiredService<FinancialApp.Infrastructure.Payments.Stripe.StripePaymentGateway>());
            return;
        }

        if (!string.Equals(provider, "Fake", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Gateway de pagamento '{provider}' não implementado. Use Payments:Provider=Stripe ou Fake.");
        }

        services.AddOptions<FinancialApp.Infrastructure.Payments.Fake.FakeGatewayOptions>()
            .Bind(configuration.GetSection(FinancialApp.Infrastructure.Payments.Fake.FakeGatewayOptions.SectionName));
        services.AddSingleton<FinancialApp.Infrastructure.Payments.Fake.FakePaymentGateway>();
        services.AddSingleton<FinancialApp.Application.Billing.IPaymentGateway>(sp =>
            sp.GetRequiredService<FinancialApp.Infrastructure.Payments.Fake.FakePaymentGateway>());
        services.AddSingleton<FinancialApp.Infrastructure.Payments.Fake.FakeGatewaySimulator>();
    }

    internal static DbContextOptionsBuilder ConfigureAppDbContext(this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable("__ef_migrations_history", Schemas.Infra)
                .MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention();
}
