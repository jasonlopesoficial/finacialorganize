using System.Text.Json;
using DotNet.Testcontainers.Builders;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Email;
using Microsoft.Extensions.Options;

namespace FinancialApp.IntegrationTests.Email;

/// <summary>Envio SMTP real (MailKit) para um Mailpit temporário, conferido pela API HTTP do Mailpit.</summary>
public sealed class SmtpEmailSenderTests
{
    [Fact]
    public async Task Sends_html_and_text_through_smtp()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var mailpit = new ContainerBuilder("axllent/mailpit:v1.31.3")
            .WithLabel("com.docker.compose.project", "financialapp-tests")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/livez")))
            .Build();
        await mailpit.StartAsync(ct);

        var sender = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            From = "nao-responda@financialapp.local",
            Smtp = new SmtpOptions { Host = mailpit.Hostname, Port = mailpit.GetMappedPublicPort(1025) },
        }));

        await sender.SendAsync(new EmailMessage("maria@exemplo.com", "Confirme seu e-mail", "<p>Olá, Maria</p>", "Olá, Maria"), ct);

        using var http = new HttpClient { BaseAddress = new Uri($"http://{mailpit.Hostname}:{mailpit.GetMappedPublicPort(8025)}") };
        using var json = JsonDocument.Parse(await http.GetStringAsync(new Uri("/api/v1/messages", UriKind.Relative), ct));
        var message = json.RootElement.GetProperty("messages")[0];
        message.GetProperty("Subject").GetString().ShouldBe("Confirme seu e-mail");
        message.GetProperty("To")[0].GetProperty("Address").GetString().ShouldBe("maria@exemplo.com");
    }
}
