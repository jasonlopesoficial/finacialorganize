using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure;
using FinancialApp.Infrastructure.Auditing;
using FinancialApp.Infrastructure.Tenancy;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.IntegrationTests.Auditing;

public sealed class AuditServiceTests(PostgresFixture db) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Records_actor_workspace_and_sanitized_metadata_independently()
    {
        var ct = TestContext.Current.CancellationToken;
        var userId = Guid.CreateVersion7();
        var workspaceId = Guid.CreateVersion7();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = db.ConnectionString })
            .Build());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(workspaceId);

        await scope.ServiceProvider.GetRequiredService<IAuditService>().RecordAsync(
            new AuditEntry(
                AuditActions.LoginFailed,
                Metadata: new Dictionary<string, string> { ["reason"] = "invalid-credentials", ["password"] = "123" },
                Succeeded: false,
                ActorUserId: userId),
            ct);

        await using var read = db.CreateContext();
        var log = await read.AuditLogs.SingleAsync(ct);
        log.Action.ShouldBe(AuditActions.LoginFailed);
        log.ActorUserId.ShouldBe(userId);
        log.ActorType.ShouldBe(AuditActorType.User);
        log.WorkspaceId.ShouldBe(workspaceId);
        log.Result.ShouldBe(AuditResult.Failure);
        log.Changes.ShouldNotBeNull().ShouldContain("invalid-credentials");
        log.Changes.ShouldNotContain("123");
    }
}
