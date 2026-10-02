using System.Net;
using FinancialApp.IntegrationTests.Infrastructure;

namespace FinancialApp.IntegrationTests.Web;

public sealed class ObservabilityTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy_without_internal_details(string path)
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri($"https://localhost{path}"), TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.ShouldBe("Healthy");
    }

    [Fact]
    public async Task Safe_correlation_id_from_client_is_echoed()
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("https://localhost/health/live"));
        request.Headers.Add("X-Correlation-Id", "abc-123");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.GetValues("X-Correlation-Id").ShouldBe(["abc-123"]);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("valor com espaços")]
    public async Task Unsafe_correlation_id_is_replaced(string unsafeId)
    {
        var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("https://localhost/health/live"));
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", unsafeId);

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var echoed = response.Headers.GetValues("X-Correlation-Id").Single();
        echoed.ShouldNotBe(unsafeId);
        echoed.ShouldMatch("^[A-Za-z0-9-]{1,64}$");
    }
}
