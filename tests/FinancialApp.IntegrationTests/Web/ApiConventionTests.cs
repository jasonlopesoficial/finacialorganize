using System.Net;
using System.Text.Json;
using FinancialApp.IntegrationTests.Infrastructure;

namespace FinancialApp.IntegrationTests.Web;

public sealed class ApiConventionTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Unknown_api_route_returns_problem_details_not_html()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("https://localhost/api/v1/rota-inexistente"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        json.RootElement.GetProperty("status").GetInt32().ShouldBe(404);
        json.RootElement.TryGetProperty("correlationId", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task OpenApi_document_is_published_outside_production()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("https://localhost/openapi/v1.json"), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("\"openapi\"");
    }
}
