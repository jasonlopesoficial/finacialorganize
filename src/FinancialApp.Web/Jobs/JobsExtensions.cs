using FinancialApp.Infrastructure;
using FinancialApp.Infrastructure.Billing;
using FinancialApp.Infrastructure.Jobs;
using FinancialApp.Infrastructure.Jobs.Billing;
using FinancialApp.Infrastructure.Outbox;
using Hangfire;
using Hangfire.PostgreSql;

namespace FinancialApp.Web.Jobs;

/// <summary>
/// Background jobs (ADR-009): Hangfire com storage PostgreSQL (schema <c>hangfire</c>, fora das migrations do EF)
/// para jobs agendados, <see cref="OutboxWorker"/> para o outbox e <see cref="PaymentEventWorker"/> para webhooks. Desligável por <c>Jobs:Enabled</c>.
/// </summary>
public static class JobsExtensions
{
    public static WebApplicationBuilder AddJobs(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(JobsOptions.SectionName);
        builder.Services.Configure<JobsOptions>(section);
        builder.Services.AddScoped<OutboxCleanupJob>();

        if (!section.GetValue(nameof(JobsOptions.Enabled), true))
        {
            return builder;
        }

        var connectionString = builder.Configuration.GetConnectionString(DependencyInjection.ConnectionStringName)!;
        builder.Services.AddHangfire(config => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(
                o => o.UseNpgsqlConnection(connectionString),
                new PostgreSqlStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = true }));
        builder.Services.AddHangfireServer();
        builder.Services.AddHostedService<OutboxWorker>();
        builder.Services.AddHostedService<PaymentEventWorker>();

        return builder;
    }

    public static WebApplication MapJobs(this WebApplication app)
    {
        var options = app.Configuration.GetSection(JobsOptions.SectionName).Get<JobsOptions>() ?? new JobsOptions();
        if (!options.Enabled)
        {
            return app;
        }

        var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
        var schedule = new RecurringJobOptions { TimeZone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone) };
        recurringJobs.AddOrUpdate<OutboxCleanupJob>(OutboxCleanupJob.RecurringJobId, job => job.RunAsync(CancellationToken.None), OutboxCleanupJob.Cron, schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Jobs.Recurring.RecurringMaterializationJob>(
            FinancialApp.Infrastructure.Jobs.Recurring.RecurringMaterializationJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Jobs.Recurring.RecurringMaterializationJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Jobs.CashFlow.CashFlowAlertJob>(
            FinancialApp.Infrastructure.Jobs.CashFlow.CashFlowAlertJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Jobs.CashFlow.CashFlowAlertJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Jobs.Notifications.DueAlertJob>(
            FinancialApp.Infrastructure.Jobs.Notifications.DueAlertJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Jobs.Notifications.DueAlertJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Jobs.Insights.InsightJob>(
            FinancialApp.Infrastructure.Jobs.Insights.InsightJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Jobs.Insights.InsightJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Jobs.Health.FinancialHealthSnapshotJob>(
            FinancialApp.Infrastructure.Jobs.Health.FinancialHealthSnapshotJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Jobs.Health.FinancialHealthSnapshotJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Privacy.AccountPurgeJob>(
            FinancialApp.Infrastructure.Privacy.AccountPurgeJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Privacy.AccountPurgeJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<FinancialApp.Infrastructure.Privacy.WorkspacePurgeJob>(
            FinancialApp.Infrastructure.Privacy.WorkspacePurgeJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            FinancialApp.Infrastructure.Privacy.WorkspacePurgeJob.Cron,
            schedule);
        recurringJobs.AddOrUpdate<SubscriptionDailyCheckJob>(
            SubscriptionDailyCheckJob.RecurringJobId,
            job => job.RunAsync(CancellationToken.None),
            SubscriptionDailyCheckJob.Cron,
            schedule);

        // Development: só requisições locais (filtro padrão do Hangfire). Demais ambientes: PlatformAdmin com 2FA na sessão.
        if (app.Environment.IsDevelopment())
        {
            app.MapHangfireDashboard("/jobs");
        }
        else
        {
            app.MapHangfireDashboard("/jobs", new DashboardOptions { Authorization = [new FinancialApp.Web.Identity.PlatformAdminDashboardFilter()] });
        }

        return app;
    }
}
