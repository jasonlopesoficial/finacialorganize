using FinancialApp.Application;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FinancialApp.IntegrationTests.Outbox;

public sealed class OutboxProcessorTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(Start);
    private readonly HandlerLog _log = new();
    private ServiceProvider _provider = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = db.ConnectionString })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddSingleton(_log);
        services.AddSingleton(new DomainEventTypeRegistry([typeof(Entity).Assembly, typeof(SampleHappened).Assembly]));
        services.AddInfrastructure(configuration);
        services.AddDomainEventHandlers(typeof(OutboxProcessorTests).Assembly);
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public async ValueTask DisposeAsync() => await _provider.DisposeAsync();

    [Fact]
    public async Task Message_is_dispatched_in_its_workspace_and_marked_processed()
    {
        var workspaceId = Guid.CreateVersion7();
        var messageId = await EnqueueAsync(new SampleHappened(Guid.CreateVersion7(), Start), workspaceId);

        var completed = await ProcessAsync();

        completed.ShouldBe(1);
        _log.Recorded.ShouldHaveSingleItem().WorkspaceId.ShouldBe(workspaceId);
        var message = await LoadAsync(messageId);
        message.ProcessedAt.ShouldBe(Start);
        message.Attempts.ShouldBe((short)0);
    }

    [Fact]
    public async Task Failure_is_retried_with_backoff_without_rerunning_completed_handlers()
    {
        _log.FailuresBeforeSuccess = 1;
        var messageId = await EnqueueAsync(new SampleHappened(Guid.CreateVersion7(), Start), Guid.CreateVersion7());

        (await ProcessAsync()).ShouldBe(0);

        var failed = await LoadAsync(messageId);
        failed.Attempts.ShouldBe((short)1);
        failed.NextAttemptAt.ShouldBe(Start.AddSeconds(2));
        failed.LastError.ShouldNotBeNull().ShouldContain("falha simulada");
        _log.Recorded.Count.ShouldBe(1);

        (await ProcessAsync()).ShouldBe(0, "ainda dentro do backoff");

        _clock.Advance(TimeSpan.FromSeconds(2));
        (await ProcessAsync()).ShouldBe(1);

        _log.Recorded.Count.ShouldBe(1, "o handler já concluído não pode rodar de novo");
        (await LoadAsync(messageId)).ProcessedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Unknown_event_type_is_kept_for_analysis()
    {
        await using (var context = db.CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage
            {
                OccurredAt = Start,
                NextAttemptAt = Start,
                Type = "unknown.event.v1",
                Payload = "{}",
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await ProcessAsync()).ShouldBe(0);

        await using var read = db.CreateContext();
        var message = await read.OutboxMessages.SingleAsync(TestContext.Current.CancellationToken);
        message.ProcessedAt.ShouldBeNull();
        message.LastError.ShouldNotBeNull().ShouldContain("unknown.event.v1");
    }

    private async Task<int> ProcessAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Guid> EnqueueAsync(SampleHappened domainEvent, Guid workspaceId)
    {
        var registry = _provider.GetRequiredService<DomainEventTypeRegistry>();
        var message = new OutboxMessage
        {
            OccurredAt = domainEvent.OccurredAt,
            NextAttemptAt = Start,
            Type = registry.NameOf(typeof(SampleHappened)),
            Payload = registry.Serialize(domainEvent),
            WorkspaceId = workspaceId,
        };

        await using var context = db.CreateContext();
        context.OutboxMessages.Add(message);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return message.Id;
    }

    private async Task<OutboxMessage> LoadAsync(Guid id)
    {
        await using var context = db.CreateContext();
        return await context.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id, TestContext.Current.CancellationToken);
    }
}

[DomainEventName("test.sample-happened.v1")]
public sealed record SampleHappened(Guid SampleId, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed class HandlerLog
{
    public List<(Guid SampleId, Guid WorkspaceId)> Recorded { get; } = [];

    public int FailuresBeforeSuccess { get; set; }
}

public sealed class RecordingHandler(HandlerLog log, ITenantContext tenant) : IDomainEventHandler<SampleHappened>
{
    public Task Handle(SampleHappened domainEvent, CancellationToken cancellationToken)
    {
        log.Recorded.Add((domainEvent.SampleId, tenant.WorkspaceId));
        return Task.CompletedTask;
    }
}

public sealed class FlakyHandler(HandlerLog log) : IDomainEventHandler<SampleHappened>
{
    public Task Handle(SampleHappened domainEvent, CancellationToken cancellationToken)
    {
        if (log.FailuresBeforeSuccess > 0)
        {
            log.FailuresBeforeSuccess--;
            throw new InvalidOperationException("falha simulada");
        }

        return Task.CompletedTask;
    }
}
