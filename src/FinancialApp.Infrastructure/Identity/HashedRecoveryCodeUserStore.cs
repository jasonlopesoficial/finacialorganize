using System.Security.Cryptography;
using System.Text;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Identity;

/// <summary>
/// Store do Identity que guarda os códigos de recuperação de 2FA como hash (FIN-005): o padrão do Identity os
/// grava em texto puro em <c>user_tokens</c>. Hash = SHA-256(id do usuário + código normalizado); os códigos têm
/// entropia alta e são de uso único, e o id evita reaproveitar hashes entre contas.
/// </summary>
public sealed class HashedRecoveryCodeUserStore(AppDbContext context, IdentityErrorDescriber? describer = null)
    : UserOnlyStore<ApplicationUser, AppDbContext, Guid, IdentityUserClaim<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>>(context, describer)
{
    // Mesmos nomes usados pelo UserStoreBase, para CountCodesAsync (herdado) continuar funcionando.
    private const string InternalLoginProvider = "[AspNetUserStore]";
    private const string RecoveryCodeTokenName = "RecoveryCodes";

    public override Task ReplaceCodesAsync(ApplicationUser user, IEnumerable<string> recoveryCodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var hashed = string.Join(";", recoveryCodes.Select(code => Hash(user.Id, code)));
        return SetTokenAsync(user, InternalLoginProvider, RecoveryCodeTokenName, hashed, cancellationToken);
    }

    public override async Task<bool> RedeemCodeAsync(ApplicationUser user, string code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var stored = await GetTokenAsync(user, InternalLoginProvider, RecoveryCodeTokenName, cancellationToken) ?? string.Empty;
        var codes = stored.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        var candidate = Hash(user.Id, code);

        var match = codes.FirstOrDefault(c => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c), Encoding.ASCII.GetBytes(candidate)));
        if (match is null)
        {
            return false;
        }

        codes.Remove(match);
        await SetTokenAsync(user, InternalLoginProvider, RecoveryCodeTokenName, string.Join(";", codes), cancellationToken);
        return true;
    }

    internal static string Hash(Guid userId, string code)
    {
        var normalized = code.Replace(" ", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:N}:{normalized}")));
    }
}
