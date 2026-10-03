using System.Net;
using FinancialApp.IntegrationTests.Infrastructure;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Web;

/// <summary>Página de vendas na raiz: pública para visitantes, e quem já entrou vai direto ao painel.</summary>
public sealed class LandingPageTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Visitor_sees_the_sales_page_with_price_and_trial()
    {
        var client = Client(_factory);

        var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("R$ 19,90");
        html.ShouldContain("30 dias grátis");
        html.ShouldContain("href=\"Account/Register\"");
        html.ShouldNotContain("blazor-error-ui", Case.Sensitive, "página estática, sem o shell do app");
    }

    [Fact]
    public async Task Signed_in_user_is_sent_to_the_dashboard()
    {
        await CreateAsync(_factory, "dono@exemplo.com");
        var client = Client(_factory);
        await LoginAsync(client, "dono@exemplo.com", Password);

        var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldEndWith("inicio");
    }
}
