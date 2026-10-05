using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Notifications;
using FinancialApp.Web.Email;
using FinancialApp.Web.Identity;

namespace FinancialApp.Web.Notifications;

/// <summary>
/// E-mails de alerta (FIN-081) no mesmo modelo dos e-mails da conta. O rodapé lembra onde desligar o aviso; o assunto
/// vem do produtor e nunca leva valores.
/// </summary>
public sealed class AlertEmails(EmailRenderer renderer, IEmailSender sender, AccountLinks links) : IAlertEmailNotifier
{
    public async Task SendAsync(AlertEmail email, CancellationToken cancellationToken)
    {
        var content = new EmailContent(
            email.Content.Subject,
            email.Content.Heading,
            email.Content.Heading,
            [email.Content.Paragraph],
            email.Link is null ? null : email.Content.ActionText,
            email.Link is null ? null : links.Absolute(email.Link),
            $"Você recebe este aviso porque ele está ligado nas suas preferências. Para mudar, acesse {links.Absolute("notificacoes")}.");
        await sender.SendAsync(await renderer.RenderAsync(email.RecipientEmail, content), cancellationToken);
    }
}
