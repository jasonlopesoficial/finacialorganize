using FinancialApp.Infrastructure.Auditing;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinancialApp.IntegrationTests.Persistence;

public sealed class DatabaseSchemaTests(PostgresFixture db) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Migrations_are_fully_applied()
    {
        await using var context = db.CreateContext();

        var pending = await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);

        pending.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("audit", "audit_logs")]
    [InlineData("infra", "outbox_messages")]
    [InlineData("infra", "data_protection_keys")]
    public async Task Tables_live_in_their_module_schema(string schema, string table)
    {
        var exists = await ScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = @s AND table_name = @t)",
            ("s", schema), ("t", table));

        exists.ShouldBeTrue();
    }

    [Fact]
    public async Task Outbox_round_trip_uses_jsonb_and_timestamptz()
    {
        var ct = TestContext.Current.CancellationToken;
        var occurredAt = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        await using (var context = db.CreateContext())
        {
            context.OutboxMessages.Add(new OutboxMessage
            {
                OccurredAt = occurredAt,
                NextAttemptAt = occurredAt,
                Type = "test.event",
                Payload = """{"amount":"10.50"}""",
            });
            await context.SaveChangesAsync(ct);
        }

        await using var read = db.CreateContext();
        var message = await read.OutboxMessages.SingleAsync(ct);

        message.OccurredAt.ShouldBe(occurredAt);
        message.Payload.ShouldContain("10.50");
        (await ScalarAsync<string>(
            "SELECT data_type FROM information_schema.columns WHERE table_name = 'outbox_messages' AND column_name = 'payload'"))
            .ShouldBe("jsonb");
    }

    [Fact]
    public async Task Audit_log_enum_columns_are_constrained()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = db.CreateContext();
        context.AuditLogs.Add(new AuditLog
        {
            OccurredAt = DateTimeOffset.UtcNow,
            ActorType = AuditActorType.System,
            Action = "test.action",
            Result = AuditResult.Success,
        });
        await context.SaveChangesAsync(ct);

        var invalidInsert = () => context.Database.ExecuteSqlRawAsync(
            "INSERT INTO audit.audit_logs (id, occurred_at, actor_type, action, result) VALUES (gen_random_uuid(), now(), 'hacker', 'x', 'Success')",
            ct);

        var ex = await Should.ThrowAsync<PostgresException>(invalidInsert);
        ex.ConstraintName.ShouldBe("ck_audit_logs_actor_type");
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }
}
