using System.Net;
using System.Text.RegularExpressions;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Account;

public sealed partial class TwoFactorTests(PostgresFixture db) : IAsyncLifetime
{
    private const string Email = "dani@exemplo.com";
    private FinancialAppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        // Security stamp validado a cada requisição: prova que ativar o 2FA não derruba a sessão atual.
        _factory = new FinancialAppFactory(db, configureServices: s =>
            s.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Enabling_shows_ten_codes_once_stores_only_hashes_and_keeps_current_session()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, Email);
        var client = Client(_factory);
        await LoginAsync(client, Email, Password);

        var codes = await EnableAsync(client, user);

        codes.Count.ShouldBe(10);
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var context = db.CreateContext();
        var stored = await context.UserTokens.Where(t => t.UserId == user.Id && t.Name == "RecoveryCodes").Select(t => t.Value).SingleAsync(ct);
        foreach (var code in codes)
        {
            stored.ShouldNotBeNull().ShouldNotContain(code, Case.Insensitive);
        }

        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.TwoFactorEnabled && a.ActorUserId == user.Id, ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Login_requires_the_authenticator_code_when_enabled()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, Email);
        var setup = Client(_factory);
        await LoginAsync(setup, Email, Password);
        await EnableAsync(setup, user);

        var client = Client(_factory);
        var login = await LoginAsync(client, Email, Password);
        login.Headers.Location!.ToString().ShouldContain("Account/LoginWith2fa");
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "sem o código não entra");

        var wrong = await SubmitTwoFactorAsync(client, login, "000000");
        (await SsrForm.ReadHtmlAsync(wrong, ct)).ShouldContain("Código inválido.");

        var right = await SubmitTwoFactorAsync(client, login, Totp.Compute(await KeyOfAsync(user), DateTimeOffset.UtcNow));
        right.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Recovery_code_works_only_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, Email);
        var setup = Client(_factory);
        await LoginAsync(setup, Email, Password);
        var codes = await EnableAsync(setup, user);

        var first = Client(_factory);
        await LoginAsync(first, Email, Password);
        var ok = await SsrForm.PostAsync(first, "Account/LoginWithRecoveryCode", "login-recovery-code",
            new Dictionary<string, string> { ["Input.RecoveryCode"] = codes[0] }, ct);
        ok.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var second = Client(_factory);
        await LoginAsync(second, Email, Password);
        var reused = await SsrForm.PostAsync(second, "Account/LoginWithRecoveryCode", "login-recovery-code",
            new Dictionary<string, string> { ["Input.RecoveryCode"] = codes[0] }, ct);
        (await SsrForm.ReadHtmlAsync(reused, ct)).ShouldContain("Código de recuperação inválido.");

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await users.CountRecoveryCodesAsync((await users.FindByIdAsync(user.Id.ToString()))!)).ShouldBe(9);
    }

    private async Task<IReadOnlyList<string>> EnableAsync(HttpClient client, ApplicationUser user)
    {
        var ct = TestContext.Current.CancellationToken;
        // GET cria a chave do autenticador; o POST (dentro de SsrForm) envia o código calculado a partir dela.
        await client.GetAsync(new Uri("Account/Manage/EnableAuthenticator", UriKind.Relative), ct);
        var code = Totp.Compute(await KeyOfAsync(user), DateTimeOffset.UtcNow);
        var response = await SsrForm.PostAsync(client, "Account/Manage/EnableAuthenticator", "enable-authenticator",
            new Dictionary<string, string> { ["Input.Code"] = code }, ct);
        var html = await SsrForm.ReadHtmlAsync(response, ct);
        html.ShouldContain("Guarde estes códigos agora.");
        return RecoveryCode().Matches(html).Select(m => m.Groups[1].Value).ToList();
    }

    private async Task<string> KeyOfAsync(ApplicationUser user)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await users.GetAuthenticatorKeyAsync((await users.FindByIdAsync(user.Id.ToString()))!))!;
    }

    private static Task<HttpResponseMessage> SubmitTwoFactorAsync(HttpClient client, HttpResponseMessage login, string code) =>
        SsrForm.PostAsync(client, new Uri(new Uri("https://localhost/"), login.Headers.Location!).PathAndQuery.TrimStart('/'), "login-2fa",
            new Dictionary<string, string> { ["Input.TwoFactorCode"] = code }, TestContext.Current.CancellationToken);

    [GeneratedRegex("<li><code>([^<]+)</code></li>")]
    private static partial Regex RecoveryCode();
}
