using System.Net.Http.Json;
using FinancialApp.Domain.Workspaces;
using FinancialApp.IntegrationTests.Infrastructure;
using FinancialApp.Web.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

public sealed class WorkspaceSwitchTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Switching_changes_the_workspace_used_by_every_screen_and_rejects_foreign_workspaces()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, "lia@exemplo.com", withWorkspace: false);
        var personal = await TestWorkspaces.CreateAsync(db, user.Id, "Pessoal", WorkspaceType.Individual);
        var family = await TestWorkspaces.CreateAsync(db, user.Id, "Família");
        var stranger = await CreateAsync(_factory, "estranho@exemplo.com", withWorkspace: false);
        var foreign = await TestWorkspaces.CreateAsync(db, stranger.Id, "Alheio");

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var selector = scope.ServiceProvider.GetRequiredService<WorkspaceSelector>();
            (await selector.SwitchAsync(user.Id, family.Id, ct)).ShouldBeTrue();
            (await selector.SwitchAsync(user.Id, foreign.Id, ct)).ShouldBeFalse("não é membro");
        }

        var client = Client(_factory);
        await LoginAsync(client, "lia@exemplo.com", Password);
        var context = await client.GetFromJsonAsync<WorkspaceContextResponse>(new Uri("api/v1/me/context", UriKind.Relative), ct);

        context!.CurrentWorkspaceId.ShouldBe(family.Id);
        context.Workspaces.Select(w => w.Id).ShouldBe([family.Id, personal.Id], ignoreOrder: true);
    }
}
