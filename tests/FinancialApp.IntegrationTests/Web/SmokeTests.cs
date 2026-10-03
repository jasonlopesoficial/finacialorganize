using System.Net;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinancialApp.IntegrationTests.Web;

public sealed class SmokeTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Anonymous_visitor_is_redirected_to_login()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri("https://localhost/inicio"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldContain("Account/Login");
    }

    [Fact]
    public async Task Public_account_page_renders_in_portuguese_with_design_system()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("https://localhost/Account/Register"), TestContext.Current.CancellationToken);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("lang=\"pt-BR\"");
        html.ShouldContain("Syncfusion.Blazor.Themes/fluent2");
        html.ShouldContain("Criar sua conta");
    }

    [Fact]
    public async Task Unknown_route_renders_not_found_page()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("https://localhost/rota-inexistente"), TestContext.Current.CancellationToken);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        html.ShouldContain("Página não encontrada");
    }
}
