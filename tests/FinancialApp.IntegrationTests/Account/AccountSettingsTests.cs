using System.Net;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Account;

public sealed class AccountSettingsTests(PostgresFixture db) : IAsyncLifetime
{
    private const string Email = "eva@exemplo.com";
    private const string NewPassword = "outra frase de senha comprida";
    private FinancialAppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
            s.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Change_password_requires_current_ends_other_sessions_and_keeps_this_one()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, Email);
        var other = Client(_factory);
        await LoginAsync(other, Email, Password);
        var client = Client(_factory);
        await LoginAsync(client, Email, Password);

        var wrong = await ChangePasswordAsync(client, "senha atual errada", NewPassword);
        (await SsrForm.ReadHtmlAsync(wrong, ct)).ShouldContain("A senha atual está incorreta.");

        var ok = await ChangePasswordAsync(client, Password, NewPassword);
        ok.StatusCode.ShouldBe(HttpStatusCode.Redirect);

        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "sessão atual renovada");
        (await other.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "outra sessão encerrada");
        (await LoginAsync(Client(_factory), Email, NewPassword)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        _factory.Emails.LastTo(Email).Subject.ShouldBe("Sua senha foi alterada");
        await using var context = db.CreateContext();
        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.PasswordChanged, ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task New_email_only_takes_effect_after_confirmation_and_old_address_is_notified()
    {
        var ct = TestContext.Current.CancellationToken;
        var user = await CreateAsync(_factory, Email);
        var client = Client(_factory);
        await LoginAsync(client, Email, Password);

        var request = await RequestEmailChangeAsync(client, "eva.nova@exemplo.com");
        (await SsrForm.ReadHtmlAsync(request, ct)).ShouldContain("Enviamos um link de confirmação para o novo e-mail");

        await using (var before = db.CreateContext())
        {
            (await before.Users.SingleAsync(u => u.Id == user.Id, ct)).Email.ShouldBe(Email, "ainda não confirmado");
        }

        var link = CapturingEmailSender.ActionLink(_factory.Emails.LastTo("eva.nova@exemplo.com"));
        var confirm = await client.GetAsync(new Uri(link), ct);
        (await SsrForm.ReadHtmlAsync(confirm, ct)).ShouldContain("E-mail alterado");

        await using var context = db.CreateContext();
        var updated = await context.Users.SingleAsync(u => u.Id == user.Id, ct);
        updated.Email.ShouldBe("eva.nova@exemplo.com");
        updated.UserName.ShouldBe("eva.nova@exemplo.com");
        var notice = _factory.Emails.LastTo(Email);
        notice.Subject.ShouldBe("O e-mail da sua conta foi alterado");
        notice.TextBody.ShouldContain("ev***@exemplo.com");
        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.EmailChanged, ct)).ShouldBeTrue();
        (await LoginAsync(Client(_factory), "eva.nova@exemplo.com", Password)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Requesting_an_address_already_in_use_is_neutral()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, Email);
        await CreateAsync(_factory, "ocupado@exemplo.com");
        var client = Client(_factory);
        await LoginAsync(client, Email, Password);

        var response = await RequestEmailChangeAsync(client, "ocupado@exemplo.com");

        (await SsrForm.ReadHtmlAsync(response, ct)).ShouldContain("Enviamos um link de confirmação para o novo e-mail");
        _factory.Emails.Sent.Count(m => m.To == "ocupado@exemplo.com").ShouldBe(0);
    }

    [Fact]
    public async Task Fin006_sign_out_everywhere_keeps_only_this_session()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, Email);
        var other = Client(_factory);
        await LoginAsync(other, Email, Password);
        var client = Client(_factory);
        await LoginAsync(client, Email, Password);

        var response = await SsrForm.PostAsync(client, "Account/Manage/Sessions", "revoke-sessions", new Dictionary<string, string>(), ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await client.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "esta sessão continua");
        (await other.GetAsync(new Uri("/inicio", UriKind.Relative), ct)).StatusCode.ShouldBe(HttpStatusCode.Redirect, "outro dispositivo desconectado");
        await using var context = db.CreateContext();
        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.SessionsRevoked, ct)).ShouldBeTrue();
    }

    private static Task<HttpResponseMessage> ChangePasswordAsync(HttpClient client, string current, string next) =>
        SsrForm.PostAsync(client, "Account/Manage/ChangePassword", "change-password", new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = current,
            ["Input.NewPassword"] = next,
            ["Input.ConfirmPassword"] = next,
        }, TestContext.Current.CancellationToken);

    private static Task<HttpResponseMessage> RequestEmailChangeAsync(HttpClient client, string email) =>
        SsrForm.PostAsync(client, "Account/Manage/Email", "change-email",
            new Dictionary<string, string> { ["Input.NewEmail"] = email }, TestContext.Current.CancellationToken);
}
