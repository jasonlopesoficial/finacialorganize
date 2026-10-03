using System.Net;
using System.Net.Http.Json;
using FinancialApp.Domain.Workspaces;
using FinancialApp.IntegrationTests.Infrastructure;
using FinancialApp.Web.Tenancy;
using Microsoft.EntityFrameworkCore;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Tenancy;

public sealed class CreateWorkspaceTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task User_without_workspace_is_sent_to_onboarding_and_creates_a_family_workspace()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, "lopes@exemplo.com", withWorkspace: false);
        var client = Client(_factory);
        await LoginAsync(client, "lopes@exemplo.com", Password);

        var home = await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct);
        home.Headers.Location!.ToString().ShouldContain("onboarding/workspace");

        var created = await ChooseAsync(client, WorkspaceType.Family, "Família Lopes");
        created.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // FIN-008: espaço novo segue para a etapa de assinatura (sem assinatura, o app leva até ela).
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).Headers.Location!.ToString().ShouldContain("assinatura");
        var context = await client.GetFromJsonAsync<WorkspaceContextResponse>(new Uri("api/v1/me/context", UriKind.Relative), ct);
        context!.Workspaces.ShouldHaveSingleItem().Name.ShouldBe("Família Lopes");
        context.CurrentRole.ShouldBe("Owner");

        await using var read = db.CreateContext();
        var workspace = await read.Set<Workspace>().SingleAsync(ct);
        workspace.Type.ShouldBe(WorkspaceType.Family);
        workspace.OwnerUserId.ShouldBe(user.Id);
        (await read.OutboxMessages.AnyAsync(m => m.Type == "tenancy.workspace-created.v1" && m.WorkspaceId == workspace.Id, ct)).ShouldBeTrue();
        (await read.AuditLogs.AnyAsync(a => a.Action == "workspace.created", ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Name_is_required()
    {
        await CreateAsync(_factory, "lopes@exemplo.com", withWorkspace: false);
        var client = Client(_factory);
        await LoginAsync(client, "lopes@exemplo.com", Password);

        var response = await ChooseAsync(client, WorkspaceType.Individual, "");

        (await SsrForm.ReadHtmlAsync(response, TestContext.Current.CancellationToken)).ShouldContain("Informe um nome.");
    }

    [Fact]
    public async Task Owner_can_have_at_most_one_workspace_of_each_type()
    {
        await CreateAsync(_factory, "lopes@exemplo.com");
        var client = Client(_factory);
        await LoginAsync(client, "lopes@exemplo.com", Password);

        var response = await ChooseAsync(client, WorkspaceType.Individual, "Outro pessoal");

        (await SsrForm.ReadHtmlAsync(response, TestContext.Current.CancellationToken)).ShouldContain("Você já tem um espaço deste tipo.");
    }

    private static Task<HttpResponseMessage> ChooseAsync(HttpClient client, WorkspaceType type, string name) =>
        SsrForm.PostAsync(client, "onboarding/workspace", "choose-workspace", new Dictionary<string, string>
        {
            ["Input.Type"] = type.ToString(),
            ["Input.Name"] = name,
        }, TestContext.Current.CancellationToken);
}
