using System.Net;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.IntegrationTests.Web;

public sealed class SecurityBaselineTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData("/")]
    [InlineData("/Account/Register")]
    [InlineData("/api/v1/meta")]
    public async Task Responses_carry_security_headers(string path)
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("https://localhost" + path), TestContext.Current.CancellationToken);

        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        response.Headers.GetValues("Referrer-Policy").Single().ShouldBe("strict-origin-when-cross-origin");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("frame-ancestors 'none'");
        response.Headers.Contains("Content-Security-Policy-Report-Only").ShouldBeFalse("CSP aplicada, não só relatada");
    }

    [Fact]
    public async Task Import_map_inline_script_is_authorized_only_by_the_request_nonce()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("https://localhost/Account/Register"), TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        var nonce = System.Text.RegularExpressions.Regex.Match(policy, "'nonce-([^']+)'").Groups[1].Value;
        nonce.ShouldNotBeNullOrEmpty();
        var scriptSrc = policy.Split(';').Select(d => d.Trim()).Single(d => d.StartsWith("script-src", StringComparison.Ordinal));
        scriptSrc.ShouldNotContain("unsafe-inline");
        html.ShouldContain($"<script type=\"importmap\" nonce=\"{nonce}\"");
    }

    [Fact]
    public async Task Api_is_rate_limited_with_problem_details_and_retry_after()
    {
        var client = _factory.CreateClient();
        HttpResponseMessage? last = null;

        for (var i = 0; i < 121; i++)
        {
            last = await client.GetAsync(new Uri("https://localhost/api/v1/meta"), TestContext.Current.CancellationToken);
        }

        last!.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        last.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        last.Headers.Contains("Retry-After").ShouldBeTrue();
    }

    [Fact]
    public async Task Data_protection_keys_are_persisted_in_postgres()
    {
        using var scope = _factory.Services.CreateScope();
        var protector = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");

        protector.Unprotect(protector.Protect("segredo")).ShouldBe("segredo");

        await using var context = db.CreateContext();
        (await context.DataProtectionKeys.CountAsync(TestContext.Current.CancellationToken)).ShouldBeGreaterThan(0);
    }
}
