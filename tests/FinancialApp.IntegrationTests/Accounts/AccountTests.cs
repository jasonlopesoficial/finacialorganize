using System.Net;
using System.Net.Http.Json;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Accounts;

public sealed class AccountTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateOnly Yesterday = DateOnly.FromDateTime(DateTimeOffset.UtcNow.AddDays(-1).UtcDateTime);

    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member), (_viewer.Id, WorkspaceRole.Viewer));
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Owner_creates_accounts_and_sees_consolidated_balance()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 2000m, Yesterday))).IsSuccess.ShouldBeTrue();
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Carteira", AccountType.Cash, 150m))).IsSuccess.ShouldBeTrue();
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Corretora", AccountType.Investment, 10_000m))).IsSuccess.ShouldBeTrue();
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Cheque especial", AccountType.Checking, -80.25m))).IsSuccess.ShouldBeTrue();

        var overview = (await QueryAsync<GetAccountsQuery, Result<AccountsOverview>>(scope, new GetAccountsQuery())).Value;

        overview.Accounts.Count.ShouldBe(4);
        overview.ConsolidatedCurrent.ShouldBe(2069.75m, "investimento fica fora do disponível (BR-ACC-008)");
        overview.ConsolidatedProjected.ShouldBe(2069.75m);
        overview.CanManage.ShouldBeTrue();
        overview.Accounts.Single(a => a.Name == "Carteira").InitialBalanceDate.ShouldBe(overview.Today);
    }

    [Fact]
    public async Task Name_is_unique_ignoring_case_and_reusable_after_delete()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        var id = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Nubank", AccountType.Digital, 0m))).Value;

        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("  NUBANK ", AccountType.Digital, 0m))).Error.ShouldBe(AccountErrors.DuplicateName);

        (await scope.HandleAsync<DeleteAccountCommand, Result>(new DeleteAccountCommand(id))).IsSuccess.ShouldBeTrue();
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Nubank", AccountType.Digital, 0m))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Invalid_input_is_rejected()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        var future = DateOnly.FromDateTime(DateTimeOffset.UtcNow.AddDays(3).UtcDateTime);

        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Conta", AccountType.Checking, 0m, future))).Error.ShouldBe(AccountErrors.InitialBalanceDateInFuture);
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("", AccountType.Checking, 0m))).Error.Type.ShouldBe(ErrorType.Validation);
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Conta", AccountType.Checking, 10.555m))).Error.Type.ShouldBe(ErrorType.Validation);
        (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Conta", AccountType.Checking, 0m, Color: "azul"))).Error.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task Archived_account_leaves_list_and_consolidated_until_reactivated()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        var inter = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Inter", AccountType.Digital, 500m))).Value;
        await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 100m));

        (await scope.HandleAsync<ArchiveAccountCommand, Result>(new ArchiveAccountCommand(inter))).IsSuccess.ShouldBeTrue();

        var active = (await QueryAsync<GetAccountsQuery, Result<AccountsOverview>>(scope, new GetAccountsQuery())).Value;
        active.Accounts.ShouldHaveSingleItem().Name.ShouldBe("Itaú");
        active.ConsolidatedCurrent.ShouldBe(100m);

        var all = (await QueryAsync<GetAccountsQuery, Result<AccountsOverview>>(scope, new GetAccountsQuery(IncludeArchived: true))).Value;
        all.Accounts.Count.ShouldBe(2);
        all.ConsolidatedCurrent.ShouldBe(100m, "arquivada nunca compõe o disponível");

        (await scope.HandleAsync<UnarchiveAccountCommand, Result>(new UnarchiveAccountCommand(inter))).IsSuccess.ShouldBeTrue();
        (await QueryAsync<GetAccountsQuery, Result<AccountsOverview>>(scope, new GetAccountsQuery())).Value.ConsolidatedCurrent.ShouldBe(600m);
    }

    [Fact]
    public async Task Member_and_viewer_see_accounts_but_cannot_manage()
    {
        Guid id;
        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            id = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 100m))).Value;
        }

        foreach (var userId in new[] { _member.Id, _viewer.Id })
        {
            await using var scope = ActingAs.Scope(_factory, userId, _family.Id);
            var overview = (await QueryAsync<GetAccountsQuery, Result<AccountsOverview>>(scope, new GetAccountsQuery())).Value;
            overview.Accounts.ShouldHaveSingleItem();
            overview.CanManage.ShouldBeFalse();
            (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Outra", AccountType.Cash, 0m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await scope.HandleAsync<ArchiveAccountCommand, Result>(new ArchiveAccountCommand(id))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }
    }

    [Fact]
    public async Task Accounts_of_another_workspace_are_invisible_and_untouchable()
    {
        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        Guid foreign;
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            foreign = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Conta secreta", AccountType.Checking, 9_999m))).Value;
        }

        await using var mine = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        (await QueryAsync<GetAccountsQuery, Result<AccountsOverview>>(mine, new GetAccountsQuery(true))).Value.Accounts.ShouldBeEmpty();
        (await QueryAsync<GetAccountQuery, Result<AccountView>>(mine, new GetAccountQuery(foreign))).Error.ShouldBe(AccountErrors.NotFound);
        (await mine.HandleAsync<UpdateAccountCommand, Result>(new UpdateAccountCommand(foreign, "Hackeada", AccountType.Checking, 0m))).Error.ShouldBe(AccountErrors.NotFound);
        (await mine.HandleAsync<DeleteAccountCommand, Result>(new DeleteAccountCommand(foreign))).Error.ShouldBe(AccountErrors.NotFound);
        (await mine.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Conta secreta", AccountType.Checking, 0m))).IsSuccess.ShouldBeTrue("nome é único só dentro do workspace");

        await using var read = db.CreateContext(other.Id);
        (await read.Set<FinancialApp.Domain.Accounts.Account>().SingleAsync(TestContext.Current.CancellationToken)).Name.ShouldBe("Conta secreta");
    }

    [Fact]
    public async Task Api_creates_lists_and_hides_other_workspaces()
    {
        using var client = Client(_factory);
        (await LoginAsync(client, "dono@exemplo.com", Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var ct = TestContext.Current.CancellationToken;
        var baseUrl = $"api/v1/workspaces/{_family.Id}/accounts";

        var created = await client.PostAsJsonAsync(baseUrl, new { name = "Nubank", type = "Digital", initialBalance = 1250.00m, initialBalanceDate = Yesterday }, ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        created.Headers.Location!.ToString().ShouldStartWith($"/api/v1/workspaces/{_family.Id}/accounts/");

        var list = await client.GetStringAsync(baseUrl, ct);
        list.ShouldContain("\"name\":\"Nubank\"");
        list.ShouldContain("\"type\":\"Digital\"");
        list.ShouldContain("\"consolidatedCurrent\":1250");

        (await client.PostAsJsonAsync(baseUrl, new { name = "nubank", type = "Digital", initialBalance = 0m }, ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await client.PostAsJsonAsync(baseUrl, new { name = "", type = "Digital", initialBalance = 0m }, ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        (await client.GetAsync($"api/v1/workspaces/{other.Id}/accounts", ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync($"api/v1/workspaces/{Guid.CreateVersion7()}/accounts", ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Api_returns_403_when_role_cannot_manage()
    {
        using var client = Client(_factory);
        await LoginAsync(client, "membro@exemplo.com", Password);
        var ct = TestContext.Current.CancellationToken;

        (await client.GetAsync($"api/v1/workspaces/{_family.Id}/accounts", ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PostAsJsonAsync($"api/v1/workspaces/{_family.Id}/accounts", new { name = "Minha", type = "Cash", initialBalance = 0m }, ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static Task<TResult> QueryAsync<TQuery, TResult>(AsyncServiceScope scope, TQuery query)
        where TQuery : IQuery<TResult>
        where TResult : Result =>
        scope.ServiceProvider.GetRequiredService<IQueryHandler<TQuery, TResult>>().Handle(query, TestContext.Current.CancellationToken);
}
