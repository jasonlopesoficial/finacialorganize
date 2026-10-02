using System.Net.Http.Json;
using FinancialApp.Domain.Workspaces;
using FinancialApp.IntegrationTests.Infrastructure;
using FinancialApp.Web.Tenancy;
using Microsoft.EntityFrameworkCore;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

public sealed class WorkspaceResolutionTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Last_used_workspace_is_selected_among_memberships()
    {
        var user = await CreateAsync(_factory, "lia@exemplo.com", withWorkspace: false);
        var personal = await TestWorkspaces.CreateAsync(db, user.Id, "Pessoal", WorkspaceType.Individual);
        var family = await TestWorkspaces.CreateAsync(db, user.Id, "Família");
        await SetLastWorkspaceAsync(user.Id, family.Id);

        var context = await GetContextAsync("lia@exemplo.com");

        context.CurrentWorkspaceId.ShouldBe(family.Id);
        context.CurrentRole.ShouldBe("Owner");
        context.Workspaces.Select(w => w.Id).ShouldBe([family.Id, personal.Id], ignoreOrder: true);
    }

    [Fact]
    public async Task Removed_membership_is_never_selected_even_if_it_was_the_last_used()
    {
        var owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        var lia = await CreateAsync(_factory, "lia@exemplo.com", withWorkspace: false);
        var personal = await TestWorkspaces.CreateAsync(db, lia.Id, "Pessoal da Lia", WorkspaceType.Individual);
        var family = await TestWorkspaces.CreateAsync(db, owner.Id, "Família", members: (lia.Id, WorkspaceRole.Member));
        await SetLastWorkspaceAsync(lia.Id, family.Id);

        await using (var context = db.CreateContext(family.Id))
        {
            var loaded = await context.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == family.Id, TestContext.Current.CancellationToken);
            loaded.RemoveMember(owner.Id, loaded.Members.Single(m => m.UserId == lia.Id).Id, DateTimeOffset.UtcNow);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var resolved = await GetContextAsync("lia@exemplo.com");

        resolved.CurrentWorkspaceId.ShouldBe(personal.Id);
        resolved.Workspaces.ShouldNotContain(w => w.Id == family.Id);
    }

    [Fact]
    public async Task User_without_workspace_has_empty_context()
    {
        await CreateAsync(_factory, "nova@exemplo.com", withWorkspace: false);

        var context = await GetContextAsync("nova@exemplo.com");

        context.CurrentWorkspaceId.ShouldBeNull();
        context.Workspaces.ShouldBeEmpty();
    }

    private async Task<WorkspaceContextResponse> GetContextAsync(string email)
    {
        var client = Client(_factory);
        await LoginAsync(client, email, Password);
        return (await client.GetFromJsonAsync<WorkspaceContextResponse>(new Uri("api/v1/me/context", UriKind.Relative), TestContext.Current.CancellationToken))!;
    }

    private async Task SetLastWorkspaceAsync(Guid userId, Guid workspaceId)
    {
        await using var context = db.CreateContext();
        await context.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.LastWorkspaceId, workspaceId), TestContext.Current.CancellationToken);
    }
}
