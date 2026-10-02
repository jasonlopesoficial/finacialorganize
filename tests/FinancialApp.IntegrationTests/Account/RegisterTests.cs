using System.Net;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Privacy;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.IntegrationTests.Account;

public sealed class RegisterTests(PostgresFixture db) : IAsyncLifetime
{
    private const string StrongPassword = "cavalo bateria grampo correto";
    private readonly FinancialAppFactory _factory = new(db);
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost/"),
        });
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Valid_registration_creates_unconfirmed_user_with_consents_audit_and_email()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await RegisterAsync("Maria Silva", "maria@exemplo.com", StrongPassword, acceptTerms: true);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldContain("Account/RegisterConfirmation");

        await using var context = db.CreateContext();
        var user = await context.Users.SingleAsync(ct);
        user.FullName.ShouldBe("Maria Silva");
        user.EmailConfirmed.ShouldBeFalse();

        var consents = await context.Set<ConsentRecord>().Where(c => c.UserId == user.Id).ToListAsync(ct);
        consents.Select(c => c.DocumentType).ShouldBe([LegalDocumentType.TermsOfUse, LegalDocumentType.PrivacyPolicy], ignoreOrder: true);

        (await context.AuditLogs.AnyAsync(a => a.Action == AuditActions.UserRegistered && a.ActorUserId == user.Id, ct)).ShouldBeTrue();

        var email = _factory.Emails.LastTo("maria@exemplo.com");
        email.Subject.ShouldBe("Confirme seu e-mail");
        CapturingEmailSender.ActionLink(email).ShouldContain("Account/ConfirmEmail?userId=");
    }

    [Fact]
    public async Task Weak_password_shows_policy_message_and_creates_nothing()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await RegisterAsync("Maria Silva", "maria@exemplo.com", "123456789012", acceptTerms: true);
        var html = await SsrForm.ReadHtmlAsync(response, ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("Esta senha é muito comum");
        await using var context = db.CreateContext();
        (await context.Users.AnyAsync(ct)).ShouldBeFalse();
        (await context.Set<ConsentRecord>().AnyAsync(ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Terms_must_be_accepted()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await RegisterAsync("Maria Silva", "maria@exemplo.com", StrongPassword, acceptTerms: false);
        var html = await SsrForm.ReadHtmlAsync(response, ct);

        html.ShouldContain("aceite os Termos de Uso e a Política de Privacidade");
        await using var context = db.CreateContext();
        (await context.Users.AnyAsync(ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Existing_email_gets_the_same_neutral_response_and_owner_is_notified()
    {
        var ct = TestContext.Current.CancellationToken;
        await RegisterAsync("Maria Silva", "maria@exemplo.com", StrongPassword, acceptTerms: true);
        await ConfirmAllEmailsAsync();

        var response = await RegisterAsync("Outra Pessoa", "MARIA@exemplo.com", "outra frase bem longa e segura", acceptTerms: true);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldContain("Account/RegisterConfirmation");
        await using var context = db.CreateContext();
        (await context.Users.CountAsync(ct)).ShouldBe(1);
        _factory.Emails.LastTo("maria@exemplo.com").Subject.ShouldBe("Tentativa de cadastro com seu e-mail");
    }

    [Fact]
    public async Task Existing_unconfirmed_email_gets_a_new_confirmation_link()
    {
        await RegisterAsync("Maria Silva", "maria@exemplo.com", StrongPassword, acceptTerms: true);

        await RegisterAsync("Maria Silva", "maria@exemplo.com", StrongPassword, acceptTerms: true);

        _factory.Emails.Sent.Count(m => m.To == "maria@exemplo.com" && m.Subject == "Confirme seu e-mail").ShouldBe(2);
    }

    private Task<HttpResponseMessage> RegisterAsync(string name, string email, string password, bool acceptTerms) =>
        SsrForm.PostAsync(_client, "Account/Register", "register", new Dictionary<string, string>
        {
            ["Input.FullName"] = name,
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = password,
            ["Input.AcceptTerms"] = acceptTerms ? "true" : "false",
        }, TestContext.Current.CancellationToken);

    private async Task ConfirmAllEmailsAsync()
    {
        await using var context = db.CreateContext();
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, true), TestContext.Current.CancellationToken);
    }
}

/// <summary>Regressão: link de e-mail nunca usa o cabeçalho Host da requisição (envenenamento de link).</summary>
public sealed class EmailLinkHostTests(PostgresFixture db) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Links_use_the_configured_public_url_even_with_a_forged_host()
    {
        await using var factory = new FinancialAppFactory(db, settings: new Dictionary<string, string>
        {
            ["App:PublicBaseUrl"] = "https://app.financialapp.test",
        });
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://evil.example.com/") });

        await SsrForm.PostAsync(client, "Account/Register", "register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "Maria Silva",
            ["Input.Email"] = "maria@exemplo.com",
            ["Input.Password"] = "cavalo bateria grampo correto",
            ["Input.ConfirmPassword"] = "cavalo bateria grampo correto",
            ["Input.AcceptTerms"] = "true",
        }, TestContext.Current.CancellationToken);

        var link = CapturingEmailSender.ActionLink(factory.Emails.LastTo("maria@exemplo.com"));
        link.ShouldStartWith("https://app.financialapp.test/Account/ConfirmEmail");
        link.ShouldNotContain("evil.example.com");
    }
}
