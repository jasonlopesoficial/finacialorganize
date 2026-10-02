using FinancialApp.Application.Common.Abstractions;

namespace FinancialApp.Web.Email;

/// <summary>
/// E-mails da conta (FIN-001 a FIN-007). Envio inline: falha de SMTP não interrompe o fluxo (o usuário pode reenviar)
/// e tokens não ficam persistidos em fila. Tom de voz de docs/03-user-journeys.md: claro, calmo, sem culpa.
/// </summary>
public sealed partial class AccountEmails(EmailRenderer renderer, IEmailSender sender, ILogger<AccountEmails> logger)
{
    private const string SecurityFootnote =
        "Se não foi você, ignore esta mensagem. Sua conta continua protegida e ninguém terá acesso sem o link acima.";

    public Task SendConfirmationLinkAsync(string to, string url, CancellationToken ct) => SendAsync(to, new EmailContent(
        "Confirme seu e-mail",
        "Falta só um passo para começar a organizar suas finanças.",
        "Confirme seu e-mail",
        ["Recebemos seu cadastro. Para ativar sua conta, confirme que este e-mail é seu.", "O link vale por 24 horas."],
        "Confirmar e-mail",
        url,
        SecurityFootnote), ct);

    public Task SendExistingAccountNoticeAsync(string to, string loginUrl, string resetUrl, CancellationToken ct) => SendAsync(to, new EmailContent(
        "Tentativa de cadastro com seu e-mail",
        "Alguém tentou criar uma conta com este e-mail.",
        "Você já tem uma conta",
        [
            "Alguém tentou criar uma nova conta usando este e-mail, mas ele já está cadastrado. Nenhuma conta nova foi criada.",
            $"Se foi você, basta entrar normalmente. Esqueceu a senha? Redefina em: {resetUrl}",
        ],
        "Entrar na minha conta",
        loginUrl,
        "Se não foi você, nenhuma ação é necessária."), ct);

    public Task SendPasswordResetLinkAsync(string to, string url, CancellationToken ct) => SendAsync(to, new EmailContent(
        "Redefinição de senha",
        "Use o link para criar uma nova senha.",
        "Redefinir sua senha",
        ["Recebemos um pedido para redefinir a senha da sua conta.", "O link vale por 1 hora e só pode ser usado uma vez."],
        "Criar nova senha",
        url,
        SecurityFootnote), ct);

    public Task SendPasswordChangedNoticeAsync(string to, CancellationToken ct) => SendAsync(to, new EmailContent(
        "Sua senha foi alterada",
        "A senha da sua conta acabou de ser alterada.",
        "Senha alterada",
        ["A senha da sua conta foi alterada e as outras sessões foram encerradas."],
        Footnote: "Se não foi você, redefina sua senha imediatamente pela opção \"Esqueci minha senha\"."), ct);

    public Task SendLockoutAlertAsync(string to, CancellationToken ct) => SendAsync(to, new EmailContent(
        "Alerta de segurança: acesso bloqueado temporariamente",
        "Houve várias tentativas de entrar na sua conta.",
        "Bloqueamos o acesso por 15 minutos",
        ["Registramos 5 tentativas seguidas de entrada com senha incorreta. Por segurança, o acesso ficará bloqueado por 15 minutos."],
        Footnote: "Se não foi você, recomendamos redefinir sua senha e ativar a verificação em duas etapas."), ct);

    public Task SendEmailChangeConfirmationAsync(string to, string url, CancellationToken ct) => SendAsync(to, new EmailContent(
        "Confirme seu novo e-mail",
        "Confirme o novo endereço para concluir a alteração.",
        "Confirme seu novo e-mail",
        ["Recebemos um pedido para usar este endereço na sua conta. A alteração só vale após a confirmação."],
        "Confirmar novo e-mail",
        url,
        SecurityFootnote), ct);

    public Task SendEmailChangedNoticeAsync(string to, string newEmailMasked, CancellationToken ct) => SendAsync(to, new EmailContent(
        "O e-mail da sua conta foi alterado",
        "O e-mail de acesso da sua conta mudou.",
        "E-mail de acesso alterado",
        [$"O e-mail de acesso da sua conta foi alterado para {newEmailMasked}."],
        Footnote: "Se não foi você, entre em contato com o suporte imediatamente."), ct);

    public Task SendInvitationAsync(string to, string workspaceName, string inviterName, string url, CancellationToken ct) => SendAsync(to, new EmailContent(
        $"{inviterName} convidou você para \"{workspaceName}\"",
        "Organize as finanças da família junto, cada pessoa com o próprio login.",
        $"Convite para \"{workspaceName}\"",
        [
            $"{inviterName} convidou você para participar do espaço financeiro \"{workspaceName}\".",
            "Para aceitar, entre (ou crie sua conta) com este mesmo e-mail. Cada pessoa usa o próprio login; ninguém precisa compartilhar senha.",
            "O convite vale por 7 dias.",
        ],
        "Ver convite",
        url,
        "Se você não esperava este convite, ignore esta mensagem."), ct);

    private async Task SendAsync(string to, EmailContent content, CancellationToken ct)
    {
        try
        {
            var message = await renderer.RenderAsync(to, content);
            await sender.SendAsync(message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sem destinatário nem corpo no log (dado pessoal e possível token).
            LogSendFailed(logger, ex, content.Subject);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao enviar e-mail transacional \"{Subject}\".")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string subject);

    /// <summary>Mascara e-mail para avisos (ex.: "jo***@exemplo.com").</summary>
    public static string Mask(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 2 ? "***" + email[Math.Max(at, 0)..] : email[..2] + "***" + email[at..];
    }
}
