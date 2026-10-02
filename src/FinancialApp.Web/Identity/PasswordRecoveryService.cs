using System.Text;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Web.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace FinancialApp.Web.Identity;

public enum PasswordResetStatus
{
    Succeeded,
    InvalidLink,
    Rejected,
}

public sealed record PasswordResetOutcome(PasswordResetStatus Status, IReadOnlyList<string> Errors);

/// <summary>
/// Recuperação de senha (FIN-004): resposta neutra, token de uso único com validade de 1 h, encerramento das
/// demais sessões (troca do security stamp), liberação de bloqueio, aviso por e-mail e auditoria.
/// </summary>
public sealed class PasswordRecoveryService(
    UserManager<ApplicationUser> users,
    AccountEmails emails,
    AccountLinks links,
    IAuditService audit)
{
    public async Task RequestAsync(string email, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || !await users.IsEmailConfirmedAsync(user))
        {
            // Sem revelar se a conta existe ou está confirmada.
            return;
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var url = links.WithQuery("Account/ResetPassword", new Dictionary<string, object?>
        {
            ["userId"] = user.Id,
            ["code"] = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)),
        });

        await emails.SendPasswordResetLinkAsync(user.Email!, url, ct);
        await audit.RecordAsync(new AuditEntry(AuditActions.PasswordResetRequested, "User", user.Id, ActorUserId: user.Id), ct);
    }

    public async Task<PasswordResetOutcome> ResetAsync(string? userId, string? code, string newPassword, CancellationToken ct)
    {
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        var token = Decode(code);
        if (user is null || token is null)
        {
            return new(PasswordResetStatus.InvalidLink, []);
        }

        // ResetPasswordAsync valida o token e troca o security stamp: invalida o próprio link e as outras sessões.
        var result = await users.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
                ? new(PasswordResetStatus.InvalidLink, [])
                : new(PasswordResetStatus.Rejected, result.Errors.Select(e => e.Description).ToList());
        }

        // Quem provou acesso ao e-mail não deve continuar bloqueado por tentativas antigas.
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);

        await audit.RecordAsync(new AuditEntry(AuditActions.PasswordReset, "User", user.Id, ActorUserId: user.Id), ct);
        await emails.SendPasswordChangedNoticeAsync(user.Email!, ct);
        return new(PasswordResetStatus.Succeeded, []);
    }

    private static string? Decode(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
