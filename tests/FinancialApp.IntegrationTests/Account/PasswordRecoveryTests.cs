using System.Net;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Account;

public sealed class PasswordRecoveryTests(PostgresFixture db) : IAsyncLifetime
{
    private const string Email = "carla@exemplo.com";
    private const string NewPassword = "nova frase de senha bem longa";

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Reset_changes_password_ends_other_sessions_and_link_is_single_use()
    {
        var ct = TestContext.Current.CancellationToken;
        // Validação do security stamp a cada requisição, para observar o encerramento de sessão sem esperar 5 min.
        await using var factory = new FinancialAppFactory(db, configureServices: s =>
            s.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));
        await CreateAsync(factory, Email);

        var otherDevice = Client(factory);
        await LoginAsync(otherDevice, Email, Password);
        (await otherDevice.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var client = Client(factory);
        var link = await RequestLinkAsync(factory, client);
        var reset = await ResetAsync(client, link, NewPassword);

        reset.Headers.Location!.ToString().ShouldContain("Account/Login");
        (await otherDevice.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "sessão antiga encerrada");
        (await LoginAsync(Client(factory), Email, Password)).StatusCode.ShouldBe(HttpStatusCode.OK, "senha antiga não entra (página com erro)");
        (await LoginAsync(Client(factory), Email, NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        var reused = await SsrForm.ReadHtmlAsync(await ResetAsync(Client(factory), link, "outra frase de senha longa"), ct);
        reused.ShouldContain("Link inválido ou expirado");

        factory.Emails.LastTo(Email).Subject.ShouldBe("Sua senha foi alterada");
        await using var context = db.CreateContext();
        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.PasswordReset, ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Request_is_neutral_for_unknown_and_unconfirmed_accounts()
    {
        await using var factory = new FinancialAppFactory(db);
        await CreateAsync(factory, "pendente@exemplo.com", confirmed: false);
        var client = Client(factory);

        var unknown = await RequestAsync(client, "ninguem@exemplo.com");
        var pending = await RequestAsync(client, "pendente@exemplo.com");

        unknown.ShouldContain("Se houver uma conta ativa com este e-mail");
        pending.ShouldContain("Se houver uma conta ativa com este e-mail");
        factory.Emails.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Expired_link_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialAppFactory(db, configureServices: s =>
            s.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMilliseconds(1)));
        await CreateAsync(factory, Email);
        var client = Client(factory);
        var link = await RequestLinkAsync(factory, client);
        await Task.Delay(20, ct);

        var html = await SsrForm.ReadHtmlAsync(await ResetAsync(client, link, NewPassword), ct);

        html.ShouldContain("Link inválido ou expirado");
    }

    [Fact]
    public async Task Reset_unlocks_a_locked_account()
    {
        await using var factory = new FinancialAppFactory(db);
        await CreateAsync(factory, Email);
        var client = Client(factory);
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(client, Email, "senha errada qualquer");
        }

        var link = await RequestLinkAsync(factory, client);
        await ResetAsync(client, link, NewPassword);

        (await LoginAsync(Client(factory), Email, NewPassword)).Headers.Location!.ToString().ShouldNotContain("Lockout");
    }

    private static async Task<string> RequestLinkAsync(FinancialAppFactory factory, HttpClient client)
    {
        await RequestAsync(client, Email);
        return CapturingEmailSender.ActionLink(factory.Emails.Sent.Last(m => m.To == Email && m.Subject == "Redefinição de senha"));
    }

    private static async Task<string> RequestAsync(HttpClient client, string email)
    {
        var response = await SsrForm.PostAsync(client, "Account/ForgotPassword", "forgot-password",
            new Dictionary<string, string> { ["Input.Email"] = email }, TestContext.Current.CancellationToken);
        return await SsrForm.ReadHtmlAsync(response, TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string link, string password)
    {
        var relative = new Uri(link).PathAndQuery.TrimStart('/');
        return SsrForm.PostAsync(client, relative, "reset-password", new Dictionary<string, string>
        {
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = password,
        }, TestContext.Current.CancellationToken);
    }
}
