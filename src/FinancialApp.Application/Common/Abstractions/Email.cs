namespace FinancialApp.Application.Common.Abstractions;

/// <summary>Mensagem pronta para envio (HTML + alternativa em texto, exigida por acessibilidade e antispam).</summary>
public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Envio de e-mail. Provedor real depende da decisão D8; em desenvolvimento usa SMTP local (Mailpit).
/// Nunca registrar o corpo em log: pode conter links com tokens.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
