using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using QRCoder;

namespace FinancialApp.Web.Identity;

public sealed record TwoFactorStatus(bool Enabled, bool HasAuthenticator, int RecoveryCodesLeft, bool MachineRemembered);

public sealed record AuthenticatorSetup(string SharedKey, string AuthenticatorUri, string QrCodeSvg);

public enum TwoFactorLoginStatus
{
    Succeeded,
    LockedOut,
    Invalid,
    SessionExpired,
}

/// <summary>
/// 2FA por aplicativo autenticador (TOTP) e códigos de recuperação (FIN-005), conforme o template oficial do Identity.
/// Após ativar/desativar, a sessão atual é renovada: a troca do security stamp encerra só as <i>outras</i> sessões.
/// </summary>
public sealed class TwoFactorService(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    UrlEncoder urlEncoder,
    IAuditService audit)
{
    public const int RecoveryCodeCount = 10;
    private const string Issuer = "FinancialApp";

    public async Task<ApplicationUser> GetUserAsync(ClaimsPrincipal principal) =>
        await users.GetUserAsync(principal) ?? throw new InvalidOperationException("Usuário autenticado não encontrado.");

    public async Task<TwoFactorStatus> GetStatusAsync(ApplicationUser user) => new(
        await users.GetTwoFactorEnabledAsync(user),
        await users.GetAuthenticatorKeyAsync(user) is not null,
        await users.CountRecoveryCodesAsync(user),
        await signIn.IsTwoFactorClientRememberedAsync(user));

    public async Task<AuthenticatorSetup> GetSetupAsync(ApplicationUser user)
    {
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = (await users.GetAuthenticatorKeyAsync(user))!;
            // Gerar a chave troca o security stamp; sem renovar, só abrir esta página derrubaria a própria sessão.
            await signIn.RefreshSignInAsync(user);
        }

        var uri = string.Format(
            CultureInfo.InvariantCulture,
            "otpauth://totp/{0}:{1}?secret={2}&issuer={0}&digits=6",
            urlEncoder.Encode(Issuer),
            urlEncoder.Encode(user.Email!),
            key);

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(data).GetGraphic(4);

        return new AuthenticatorSetup(FormatKey(key), uri, svg);
    }

    /// <summary>Confirma o código do app e ativa o 2FA. Retorna os códigos de recuperação (exibidos uma única vez), ou nulo se o código for inválido.</summary>
    public async Task<IReadOnlyList<string>?> EnableAsync(ApplicationUser user, string code, CancellationToken ct)
    {
        var valid = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Normalize(code));
        if (!valid)
        {
            return null;
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount))!.ToList();
        await signIn.RefreshSignInAsync(user);
        await AuditAsync(AuditActions.TwoFactorEnabled, user.Id, ct);
        return codes;
    }

    public async Task DisableAsync(ApplicationUser user, CancellationToken ct)
    {
        await users.SetTwoFactorEnabledAsync(user, false);
        await signIn.RefreshSignInAsync(user);
        await AuditAsync(AuditActions.TwoFactorDisabled, user.Id, ct);
    }

    public async Task<IReadOnlyList<string>> RegenerateRecoveryCodesAsync(ApplicationUser user, CancellationToken ct)
    {
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount))!.ToList();
        await AuditAsync(AuditActions.RecoveryCodesGenerated, user.Id, ct);
        return codes;
    }

    public async Task ResetAuthenticatorAsync(ApplicationUser user, CancellationToken ct)
    {
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await signIn.RefreshSignInAsync(user);
        await AuditAsync(AuditActions.AuthenticatorReset, user.Id, ct);
    }

    public async Task ForgetThisBrowserAsync() => await signIn.ForgetTwoFactorClientAsync();

    public async Task<TwoFactorLoginStatus> SignInWithAuthenticatorAsync(string code, bool rememberMe, bool rememberMachine, CancellationToken ct)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            return TwoFactorLoginStatus.SessionExpired;
        }

        var result = await signIn.TwoFactorAuthenticatorSignInAsync(Normalize(code), rememberMe, rememberMachine);
        return await AuditLoginAsync(user, result, usedRecoveryCode: false, ct);
    }

    public async Task<TwoFactorLoginStatus> SignInWithRecoveryCodeAsync(string code, CancellationToken ct)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            return TwoFactorLoginStatus.SessionExpired;
        }

        var result = await signIn.TwoFactorRecoveryCodeSignInAsync(code.Replace(" ", string.Empty, StringComparison.Ordinal));
        return await AuditLoginAsync(user, result, usedRecoveryCode: true, ct);
    }

    private async Task<TwoFactorLoginStatus> AuditLoginAsync(ApplicationUser user, SignInResult result, bool usedRecoveryCode, CancellationToken ct)
    {
        if (result.Succeeded)
        {
            await AuditAsync(usedRecoveryCode ? AuditActions.RecoveryCodeUsed : AuditActions.LoginSucceeded, user.Id, ct);
            if (usedRecoveryCode)
            {
                await AuditAsync(AuditActions.LoginSucceeded, user.Id, ct);
            }

            return TwoFactorLoginStatus.Succeeded;
        }

        await audit.RecordAsync(
            new AuditEntry(
                result.IsLockedOut ? AuditActions.LockedOut : AuditActions.LoginFailed,
                "User",
                user.Id,
                new Dictionary<string, string> { ["reason"] = usedRecoveryCode ? "invalid-recovery-code" : "invalid-2fa-code" },
                Succeeded: false,
                ActorUserId: user.Id),
            ct);
        return result.IsLockedOut ? TwoFactorLoginStatus.LockedOut : TwoFactorLoginStatus.Invalid;
    }

    private Task AuditAsync(string action, Guid userId, CancellationToken ct) =>
        audit.RecordAsync(new AuditEntry(action, "User", userId, ActorUserId: userId), ct);

    private static string Normalize(string code) =>
        code.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);

    private static string FormatKey(string key)
    {
        var result = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4)
        {
            result.Append(key.AsSpan(i, Math.Min(4, key.Length - i))).Append(' ');
        }

        return result.ToString().TrimEnd().ToLowerInvariant();
    }
}
