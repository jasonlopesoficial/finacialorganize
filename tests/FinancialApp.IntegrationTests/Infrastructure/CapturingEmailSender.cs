using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using FinancialApp.Application.Common.Abstractions;

namespace FinancialApp.IntegrationTests.Infrastructure;

/// <summary>Captura e-mails em memória para os testes lerem assunto, destinatário e links de ação.</summary>
public sealed partial class CapturingEmailSender : IEmailSender
{
    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage LastTo(string to) => Sent.Last(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase));

    /// <summary>Primeiro link absoluto do corpo em texto (o botão de ação).</summary>
    public static string ActionLink(EmailMessage message) => LinkPattern().Match(message.TextBody).Value;

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();
}
