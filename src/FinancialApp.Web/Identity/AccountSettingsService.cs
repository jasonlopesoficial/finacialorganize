using System.Text;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Web.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace FinancialApp.Web.Identity;

public sealed record SettingsOutcome(bool Succeeded, IReadOnlyList<string> Errors)
{
    public static readonly SettingsOutcome Ok = new(true, []);

    public static SettingsOutcome Fail(params string[] errors) => new(false, errors);
}

/// <summary>
/// Alteração de senha e de e-mail (FIN-007). Senha exige a atual; e-mail só muda após confirmação pelo novo
/// endereço, com aviso ao antigo. Ambas trocam o security stamp (encerram outras sessões) e renovam a atual.
/// </summary>
public sealed class AccountSettingsService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    AccountEmails emails,
    AccountLinks links,
    IAuditService audit)
{
    public async Task<SettingsOutcome> ChangePasswordAsync(ApplicationUser user, string currentPassword, string newPassword, CancellationToken ct)
    {
        var result = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            return SettingsOutcome.Fail(result.Errors
                .Select(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? "A senha atual está incorreta." : e.Description)
                .ToArray());
        }

        await signIn.RefreshSignInAsync(user);
        await audit.RecordAsync(new AuditEntry(AuditActions.PasswordChanged, "User", user.Id, ActorUserId: user.Id), ct);
        await emails.SendPasswordChangedNoticeAsync(user.Email!, ct);
        return SettingsOutcome.Ok;
    }

    /// <summary>Envia o link de confirmação ao novo e-mail. Resposta igual se o endereço já estiver em uso (não revela contas).</summary>
    public async Task<SettingsOutcome> RequestEmailChangeAsync(ApplicationUser user, string newEmail, CancellationToken ct)
    {
        newEmail = newEmail.Trim();
        if (string.Equals(newEmail, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            return SettingsOutcome.Fail("Este já é o seu e-mail atual.");
        }

        await audit.RecordAsync(new AuditEntry(AuditActions.EmailChangeRequested, "User", user.Id, ActorUserId: user.Id), ct);
        if (await users.FindByEmailAsync(newEmail) is not null)
        {
            return SettingsOutcome.Ok;
        }

        var token = await users.GenerateChangeEmailTokenAsync(user, newEmail);
        var url = links.WithQuery("Account/ConfirmEmailChange", new Dictionary<string, object?>
        {
            ["userId"] = user.Id,
            ["email"] = newEmail,
            ["code"] = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)),
        });
        await emails.SendEmailChangeConfirmationAsync(newEmail, url, ct);
        return SettingsOutcome.Ok;
    }

    public async Task<SettingsOutcome> ConfirmEmailChangeAsync(string? userId, string? newEmail, string? code, CancellationToken ct)
    {
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        if (user is null || string.IsNullOrWhiteSpace(newEmail) || string.IsNullOrWhiteSpace(code))
        {
            return SettingsOutcome.Fail("Link inválido ou expirado.");
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return SettingsOutcome.Fail("Link inválido ou expirado.");
        }

        var oldEmail = user.Email!;
        var changed = await users.ChangeEmailAsync(user, newEmail, token);
        if (!changed.Succeeded)
        {
            return SettingsOutcome.Fail(changed.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
                ? "Link inválido ou expirado."
                : "Não foi possível alterar o e-mail.");
        }

        // O e-mail é também o nome de usuário (login).
        await users.SetUserNameAsync(user, newEmail);
        if (signIn.Context.User.Identity?.IsAuthenticated == true && users.GetUserId(signIn.Context.User) == userId)
        {
            await signIn.RefreshSignInAsync(user);
        }

        await audit.RecordAsync(new AuditEntry(AuditActions.EmailChanged, "User", user.Id, ActorUserId: user.Id), ct);
        await emails.SendEmailChangedNoticeAsync(oldEmail, AccountEmails.Mask(newEmail), ct);
        return SettingsOutcome.Ok;
    }

    /// <summary>
    /// FIN-006: "sair de todos os dispositivos". Troca o security stamp (cookies antigos deixam de valer na próxima
    /// validação e circuitos Blazor caem na revalidação) e renova só a sessão atual.
    /// </summary>
    public async Task<SettingsOutcome> RevokeOtherSessionsAsync(ApplicationUser user, CancellationToken ct)
    {
        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
        {
            return SettingsOutcome.Fail("Não foi possível encerrar as sessões.");
        }

        await signIn.RefreshSignInAsync(user);
        await audit.RecordAsync(new AuditEntry(AuditActions.SessionsRevoked, "User", user.Id, ActorUserId: user.Id), ct);
        return SettingsOutcome.Ok;
    }
}
