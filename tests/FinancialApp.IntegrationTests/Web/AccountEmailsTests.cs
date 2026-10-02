using FinancialApp.IntegrationTests.Infrastructure;
using FinancialApp.Web.Email;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.IntegrationTests.Web;

public sealed class AccountEmailsTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Confirmation_email_has_html_text_and_working_link()
    {
        const string url = "https://localhost/Account/ConfirmEmail?userId=1&code=abc&x=<y>";
        using var scope = _factory.Services.CreateScope();

        await scope.ServiceProvider.GetRequiredService<AccountEmails>()
            .SendConfirmationLinkAsync("maria@exemplo.com", url, TestContext.Current.CancellationToken);

        var message = _factory.Emails.LastTo("maria@exemplo.com");
        message.Subject.ShouldBe("Confirme seu e-mail");
        message.HtmlBody.ShouldContain("lang=\"pt-BR\"");
        message.HtmlBody.ShouldNotContain("<y>", customMessage: "conteúdo dinâmico precisa ser codificado no HTML");
        message.TextBody.ShouldContain("O link vale por 24 horas.");
        CapturingEmailSender.ActionLink(message).ShouldBe(url);
    }

    [Theory]
    [InlineData("maria.silva@exemplo.com", "ma***@exemplo.com")]
    [InlineData("ab@x.com", "***@x.com")]
    public void Email_is_masked_in_notices(string email, string expected) => AccountEmails.Mask(email).ShouldBe(expected);
}
