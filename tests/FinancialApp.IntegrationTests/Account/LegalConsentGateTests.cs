using System.Net;
using FinancialApp.IntegrationTests.Infrastructure;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Account;

/// <summary>FIN-091: nova versão dos termos exige novo aceite antes de usar o app.</summary>
public sealed class LegalConsentGateTests(PostgresFixture db) : IAsyncLifetime
{
    private const string Email = "bia@exemplo.com";

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task New_terms_version_requires_acceptance_before_using_the_app()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var before = new FinancialAppFactory(db))
        {
            await CreateAsync(before, Email);
        }

        await using var after = new FinancialAppFactory(db, settings: new Dictionary<string, string> { ["Legal:TermsOfUseVersion"] = "2099-01-01" });
        var client = Client(after);
        await LoginAsync(client, Email, Password);

        var gated = await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct);
        gated.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        gated.Headers.Location!.ToString().ShouldContain("Account/AcceptTerms");

        var accept = await SsrForm.PostAsync(client, "Account/AcceptTerms?returnUrl=%2F", "accept-terms",
            new Dictionary<string, string> { ["Input.Accept"] = "true" }, ct);
        accept.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
