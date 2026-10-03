using System.Net;
using System.Text.RegularExpressions;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Account;

public sealed partial class LoginTests(PostgresFixture db) : IAsyncLifetime
{
    private const string Email = "ana@exemplo.com";
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Valid_credentials_sign_in_audit_and_open_the_app()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, Email);
        var client = Client(_factory);

        var login = await LoginAsync(client, Email, Password, returnUrl: "/inicio");
        var home = await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct);

        login.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        home.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SsrForm.ReadHtmlAsync(home, ct)).ShouldContain("Seu progresso", Case.Sensitive, "usuário novo vê o checklist de primeiro acesso no painel");
        await using var context = db.CreateContext();
        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.LoginSucceeded && a.ActorUserId == user.Id, ct)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(Email, "senha errada qualquer")]
    [InlineData("nao-existe@exemplo.com", Password)]
    public async Task Wrong_password_and_unknown_email_get_the_same_generic_message(string email, string password)
    {
        await CreateAsync(_factory, Email);

        var html = await SsrForm.ReadHtmlAsync(await LoginAsync(Client(_factory), email, password), TestContext.Current.CancellationToken);

        html.ShouldContain("E-mail ou senha inválidos.");
        html.ShouldNotContain("Confirme seu e-mail");
    }

    [Fact]
    public async Task Five_failures_lock_the_account_and_alert_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, Email);
        var client = Client(_factory);

        HttpResponseMessage last = null!;
        for (var i = 0; i < 6; i++)
        {
            last = await LoginAsync(client, Email, "senha errada qualquer");
        }

        last.Headers.Location!.ToString().ShouldContain("Account/Lockout");
        _factory.Emails.Sent.Count(m => m.To == Email && m.Subject.StartsWith("Alerta de segurança", StringComparison.Ordinal)).ShouldBe(1);
        (await LoginAsync(client, Email, Password)).Headers.Location!.ToString().ShouldContain("Account/Lockout", customMessage: "nem a senha certa entra durante o bloqueio");
        await using var context = db.CreateContext();
        (await context.AuditLogs.CountAsync(a => a.Action == AuditActions.LockedOut, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Unconfirmed_account_is_only_revealed_with_the_right_password()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, Email, confirmed: false);
        var client = Client(_factory);

        var wrong = await SsrForm.ReadHtmlAsync(await LoginAsync(client, Email, "senha errada qualquer"), ct);
        var right = await SsrForm.ReadHtmlAsync(await LoginAsync(client, Email, Password), ct);

        wrong.ShouldContain("E-mail ou senha inválidos.");
        right.ShouldContain("Confirme seu e-mail");
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Theory]
    [InlineData("https://evil.example.com/roubo")]
    [InlineData("//evil.example.com")]
    public async Task Return_url_never_leaves_the_site(string returnUrl)
    {
        await CreateAsync(_factory, Email);

        var response = await LoginAsync(Client(_factory), Email, Password, returnUrl);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldNotContain("evil.example.com");
    }

    [Fact]
    public async Task Logout_ends_the_session_and_is_audited()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, Email);
        var client = Client(_factory);
        await LoginAsync(client, Email, Password);
        var home = await client.GetStringAsync(new Uri("/inicio", UriKind.Relative), ct);
        var token = AntiforgeryToken().Match(home).Groups[1].Value;

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token),
        });
        var logout = await client.PostAsync(new Uri("Account/Logout", UriKind.Relative), form, ct);

        logout.Headers.Location!.ToString().ShouldContain("Account/Login");
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        await using var context = db.CreateContext();
        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.Logout, ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Login_attempts_are_rate_limited_per_ip()
    {
        var client = Client(_factory);
        HttpResponseMessage last = null!;

        for (var i = 0; i < 11; i++)
        {
            last = await LoginAsync(client, $"pessoa{i}@exemplo.com", "senha errada qualquer");
        }

        last.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}
