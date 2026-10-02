using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinancialApp.IntegrationTests.Tenancy;

public sealed class WorkspacePersistenceTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Workspace_with_owner_is_saved_and_created_event_goes_to_outbox_in_same_transaction()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await CreateUserAsync("dono@exemplo.com");
        var workspace = Workspace.Create("Família Lopes", WorkspaceType.Family, owner, "Jason", Now).Value;

        await using (var context = db.CreateContext(workspace.Id))
        {
            context.Add(workspace);
            await context.SaveChangesAsync(ct);
        }

        await using var read = db.CreateContext(workspace.Id);
        var loaded = await read.Set<Workspace>().Include(w => w.Members).SingleAsync(ct);
        loaded.ActiveMembers.ShouldHaveSingleItem().Role.ShouldBe(WorkspaceRole.Owner);
        var message = await read.OutboxMessages.SingleAsync(ct);
        message.Type.ShouldBe("tenancy.workspace-created.v1");
        message.WorkspaceId.ShouldBe(workspace.Id);
    }

    [Fact]
    public async Task Database_rejects_a_second_active_owner()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await CreateUserAsync("dono@exemplo.com");
        var workspace = Workspace.Create("Família", WorkspaceType.Family, owner, "Jason", Now).Value;
        await using (var context = db.CreateContext(workspace.Id))
        {
            context.Add(workspace);
            await context.SaveChangesAsync(ct);
        }

        var other = await CreateUserAsync("outro@exemplo.com");
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync(ct);
        await using var insert = new NpgsqlCommand(
            "INSERT INTO tenancy.workspace_members (id, workspace_id, user_id, display_name, role, relationship, status, joined_at) " +
            "VALUES (gen_random_uuid(), @w, @u, 'X', 'Owner', 'Adult', 'Active', now())", connection);
        insert.Parameters.AddWithValue("w", workspace.Id);
        insert.Parameters.AddWithValue("u", other);

        var ex = await Should.ThrowAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(ct));
        ex.ConstraintName.ShouldBe("ux_workspace_members_single_owner");
    }

    private async Task<Guid> CreateUserAsync(string email)
    {
        await using var context = db.CreateContext();
        var user = new ApplicationUser { UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(), FullName = "Teste", SecurityStamp = Guid.NewGuid().ToString() };
        context.Users.Add(user);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return user.Id;
    }
}
