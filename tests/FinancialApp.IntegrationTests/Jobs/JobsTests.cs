using FinancialApp.Infrastructure.Jobs;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.IntegrationTests.Infrastructure;
using Hangfire;
using Hangfire.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FinancialApp.IntegrationTests.Jobs;

public sealed class JobsTests(PostgresFixture db) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Hangfire_boots_on_postgres_and_registers_recurring_jobs()
    {
        await using var factory = new FinancialAppFactory(db, enableJobs: true);
        _ = factory.CreateClient();

        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();
        var recurring = connection.GetRecurringJobs();

        recurring.ShouldContain(j => j.Id == OutboxCleanupJob.RecurringJobId && j.Cron == OutboxCleanupJob.Cron);
        recurring.Single(j => j.Id == OutboxCleanupJob.RecurringJobId).TimeZoneId.ShouldBe("America/Sao_Paulo");
    }

    [Fact]
    public async Task Outbox_cleanup_removes_only_old_processed_messages()
    {
        var now = new DateTimeOffset(2026, 10, 1, 3, 0, 0, TimeSpan.Zero);
        await using (var context = db.CreateContext())
        {
            context.OutboxMessages.AddRange(
                Message("old-processed", now.AddDays(-31), processed: true),
                Message("recent-processed", now.AddDays(-5), processed: true),
                Message("old-pending", now.AddDays(-60), processed: false));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var context = db.CreateContext())
        {
            var job = new OutboxCleanupJob(context, new FakeTimeProvider(now), Options.Create(new JobsOptions()));
            (await job.RunAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        }

        await using var read = db.CreateContext();
        (await read.OutboxMessages.Select(m => m.Type).ToListAsync(TestContext.Current.CancellationToken))
            .ShouldBe(["recent-processed", "old-pending"], ignoreOrder: true);
    }

    private static OutboxMessage Message(string type, DateTimeOffset at, bool processed) => new()
    {
        OccurredAt = at,
        NextAttemptAt = at,
        Type = type,
        Payload = "{}",
        ProcessedAt = processed ? at : null,
    };
}
