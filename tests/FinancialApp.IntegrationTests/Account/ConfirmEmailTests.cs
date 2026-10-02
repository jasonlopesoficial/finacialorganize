using System.Net;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.IntegrationTests.Infrastructure;
using FinancialApp.Web.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.IntegrationTests.Account;

public sealed class ConfirmEmailTests(PostgresFixture db) : IAsyncLifetime
{
    private const string Email = "maria@exemplo.com";

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Link_confirms_email_once_and_is_audited()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialAppFactory(db);
        var client = Client(factory);
        var link = await RegisterAndGetLinkAsync(factory, client);

        var first = await SsrForm.ReadHtmlAsync(await client.GetAsync(new Uri(link), ct), ct);
        var second = await SsrForm.ReadHtmlAsync(await client.GetAsync(new Uri(link), ct), ct);

        first.ShouldContain("E-mail confirmado");
        second.ShouldContain("E-mail já confirmado");
        await using var context = db.CreateContext();
        (await context.Users.SingleAsync(ct)).EmailConfirmed.ShouldBeTrue();
        (await context.AuditLogs.CountAsync(a => a.Action == AuditActions.EmailConfirmed, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Tampered_link_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialAppFactory(db);
        var client = Client(factory);
        var link = await RegisterAndGetLinkAsync(factory, client);

        var response = await client.GetAsync(new Uri(link.Replace("code=", "code=AAAA", StringComparison.Ordinal)), ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await SsrForm.ReadHtmlAsync(response, ct)).ShouldContain("Link inválido ou expirado");
        await using var context = db.CreateContext();
        (await context.Users.SingleAsync(ct)).EmailConfirmed.ShouldBeFalse();
    }

    [Fact]
    public async Task Expired_link_offers_a_new_one()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialAppFactory(db, configureServices: services =>
            services.Configure<EmailConfirmationTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMilliseconds(1)));
        var client = Client(factory);
        var link = await RegisterAndGetLinkAsync(factory, client);
        await Task.Delay(20, ct);

        var html = await SsrForm.ReadHtmlAsync(await client.GetAsync(new Uri(link), ct), ct);

        html.ShouldContain("Link inválido ou expirado");
        html.ShouldContain("Account/ResendEmailConfirmation");
    }

    [Fact]
    public async Task Resend_is_neutral_and_only_sends_to_pending_accounts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialAppFactory(db);
        var client = Client(factory);
        await RegisterAndGetLinkAsync(factory, client);

        var unknown = await ResendAsync(client, "ninguem@exemplo.com");
        var pending = await ResendAsync(client, Email);

        unknown.ShouldContain("Se houver uma conta aguardando confirmação");
        pending.ShouldContain("Se houver uma conta aguardando confirmação");
        factory.Emails.Sent.Count(m => m.To == "ninguem@exemplo.com").ShouldBe(0);
        factory.Emails.Sent.Count(m => m.To == Email && m.Subject == "Confirme seu e-mail").ShouldBe(2);
    }

    private static HttpClient Client(FinancialAppFactory factory) => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost/"),
    });

    private static async Task<string> RegisterAndGetLinkAsync(FinancialAppFactory factory, HttpClient client)
    {
        await SsrForm.PostAsync(client, "Account/Register", "register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "Maria Silva",
            ["Input.Email"] = Email,
            ["Input.Password"] = "cavalo bateria grampo correto",
            ["Input.ConfirmPassword"] = "cavalo bateria grampo correto",
            ["Input.AcceptTerms"] = "true",
        }, TestContext.Current.CancellationToken);

        return CapturingEmailSender.ActionLink(factory.Emails.LastTo(Email));
    }

    private static async Task<string> ResendAsync(HttpClient client, string email)
    {
        var response = await SsrForm.PostAsync(client, "Account/ResendEmailConfirmation", "resend-confirmation",
            new Dictionary<string, string> { ["Input.Email"] = email }, TestContext.Current.CancellationToken);
        return await SsrForm.ReadHtmlAsync(response, TestContext.Current.CancellationToken);
    }
}
