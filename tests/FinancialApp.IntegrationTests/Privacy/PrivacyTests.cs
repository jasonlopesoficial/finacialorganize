using System.IO.Compression;
using System.Net;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Privacy;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Privacy;

/// <summary>LGPD: exportar (FIN-092) e excluir a conta (FIN-093), pelo fluxo HTTP real.</summary>
public sealed class PrivacyTests(PostgresFixture db) : IAsyncLifetime
{
    private const string OwnerEmail = "dono@exemplo.com";
    private FinancialAppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: ActingAs.Enable);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin092_export_requires_password_and_only_the_owner_downloads_within_24h()
    {
        var ct = TestContext.Current.CancellationToken;
        var (owner, family) = await OwnerWithDataAsync();
        var client = Client(_factory);
        await LoginAsync(client, OwnerEmail, Password);

        var wrong = await SsrForm.PostAsync(client, "Account/Manage/Privacy", "export-data", new Dictionary<string, string> { ["Export.Password"] = "senha errada" }, ct);
        (await SsrForm.ReadHtmlAsync(wrong, ct)).ShouldContain("Senha incorreta.");

        (await SsrForm.PostAsync(client, "Account/Manage/Privacy", "export-data", new Dictionary<string, string> { ["Export.Password"] = Password }, ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var email = _factory.Emails.LastTo(OwnerEmail);
        email.Subject.ShouldBe("Seus dados estão prontos para baixar");
        var link = new Uri(CapturingEmailSender.ActionLink(email)).PathAndQuery;

        var download = await client.GetAsync(new Uri(link, UriKind.Relative), ct);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var zip = new ZipArchive(await download.Content.ReadAsStreamAsync(ct));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        names.ShouldContain("titular.json");
        var transactions = names.Single(n => n.EndsWith("/lancamentos.csv", StringComparison.Ordinal));
        using (var reader = new StreamReader(zip.GetEntry(transactions)!.Open()))
        {
            (await reader.ReadToEndAsync(ct)).ShouldContain("Mercado do bairro");
        }

        using (var reader = new StreamReader(zip.GetEntry("titular.json")!.Open()))
        {
            (await reader.ReadToEndAsync(ct)).ShouldContain(OwnerEmail);
        }

        await CreateAsync(_factory, "outra@exemplo.com");
        var stranger = Client(_factory);
        await LoginAsync(stranger, "outra@exemplo.com", Password);
        (await stranger.GetAsync(new Uri(link, UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, "link de outra pessoa");
        (await client.GetAsync(new Uri(link.Split("token=")[0] + "token=errado", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await using var audit = db.CreateContext();
        (await audit.AuditLogs.CountAsync(a => a.Action.StartsWith("privacy.export"), ct)).ShouldBe(2);
    }

    [Fact]
    public async Task Fin093_owner_with_members_must_remove_them_first()
    {
        var ct = TestContext.Current.CancellationToken;
        var member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        var owner = await CreateAsync(_factory, OwnerEmail, withWorkspace: false);
        await TestWorkspaces.CreateAsync(db, owner.Id, "Família", WorkspaceType.Family, (member.Id, WorkspaceRole.Member));
        var client = Client(_factory);
        await LoginAsync(client, OwnerEmail, Password);

        var response = await DeleteAsync(client, Password);

        (await SsrForm.ReadHtmlAsync(response, ct)).ShouldContain("que tem outros membros");
        (await Users().FindByEmailAsync(OwnerEmail))!.DeletionRequestedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Fin093_deletion_cancels_subscription_blocks_access_and_purges_after_grace_period()
    {
        var ct = TestContext.Current.CancellationToken;
        var (owner, family) = await OwnerWithDataAsync();
        var client = Client(_factory);
        await LoginAsync(client, OwnerEmail, Password);

        var response = await DeleteAsync(client, Password);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldContain("Account/Deleted");
        _factory.Emails.LastTo(OwnerEmail).Subject.ShouldBe("Sua conta será excluída");
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "acesso encerrado na hora");
        var login = await LoginAsync(Client(_factory), OwnerEmail, Password);
        (await SsrForm.ReadHtmlAsync(login, ct)).ShouldContain("Esta conta está em exclusão");
        await using (var audit = db.CreateContext())
        {
            (await audit.AuditLogs.AnyAsync(a => a.Action == "billing.subscription.canceled", ct)).ShouldBeTrue();
            (await audit.AuditLogs.AnyAsync(a => a.Action == PrivacyActions.DeletionRequested && a.EntityId == owner.Id, ct)).ShouldBeTrue();
        }

        await RunPurgeAsync(TimeSpan.FromDays(29));
        (await TransactionCountAsync(family.Id)).ShouldBe(1, "ainda na carência");

        await RunPurgeAsync(TimeSpan.FromDays(31));

        (await TransactionCountAsync(family.Id)).ShouldBe(0);
        await using var check = db.CreateContext(family.Id);
        (await check.Set<FinancialApp.Domain.Accounts.Account>().IgnoreQueryFilters().CountAsync(ct)).ShouldBe(0);
        (await check.Set<Category>().IgnoreQueryFilters().CountAsync(ct)).ShouldBe(0);
        var workspace = await check.Set<Workspace>().SingleAsync(w => w.Id == family.Id, ct);
        workspace.Status.ShouldBe(WorkspaceStatus.Deleted);
        workspace.Name.ShouldBe("Espaço excluído");
        (await check.Set<FinancialApp.Domain.Billing.Subscription>().IgnoreQueryFilters().CountAsync(ct)).ShouldBe(1, "cobrança retida pelo prazo legal");
        var anonymized = await check.Users.SingleAsync(u => u.Id == owner.Id, ct);
        anonymized.Email.ShouldNotBe(OwnerEmail);
        anonymized.FullName.ShouldBe("Conta excluída");
        anonymized.PasswordHash.ShouldBeNull();
        anonymized.PurgedAt.ShouldNotBeNull();
        (await check.AuditLogs.AnyAsync(a => a.Action == PrivacyActions.AccountPurged && a.EntityId == owner.Id, ct)).ShouldBeTrue();
    }

    private async Task<(ApplicationUser Owner, Workspace Family)> OwnerWithDataAsync()
    {
        var owner = await CreateAsync(_factory, OwnerEmail, withWorkspace: false);
        var family = await TestWorkspaces.CreateAsync(db, owner.Id, "Família");
        await using var scope = ActingAs.Scope(_factory, owner.Id, family.Id);
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        var account = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 100m))).Value;
        await using var read = db.CreateContext(family.Id);
        var food = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.supermercado").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Mercado do bairro", 50m, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), true, account, food))).IsSuccess.ShouldBeTrue();
        return (owner, family);
    }

    private async Task RunPurgeAsync(TimeSpan later)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow + later);
        await using var factory = new FinancialAppFactory(db, configureServices: s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock)));
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AccountPurgeJob>().RunAsync(TestContext.Current.CancellationToken);
    }

    private async Task<int> TransactionCountAsync(Guid workspaceId)
    {
        await using var read = db.CreateContext(workspaceId);
        return await read.Set<Transaction>().IgnoreQueryFilters().CountAsync(t => t.WorkspaceId == workspaceId, TestContext.Current.CancellationToken);
    }

    private UserManager<ApplicationUser> Users() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, string password) =>
        SsrForm.PostAsync(client, "Account/Manage/Privacy", "delete-account", new Dictionary<string, string>
        {
            ["Delete.Password"] = password,
            ["Delete.Confirmation"] = "EXCLUIR",
        }, TestContext.Current.CancellationToken);
}
