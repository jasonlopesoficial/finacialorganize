using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Infrastructure.Identity;

/// <summary>
/// Rejeita senhas presentes em lista pública de senhas comuns (NCSC, ver recurso embutido) e senhas que contenham
/// o próprio e-mail (NIST SP 800-63B: palavras de contexto). Comprimento mínimo fica com <c>PasswordOptions</c>.
/// </summary>
public sealed class CommonPasswordValidator : IPasswordValidator<ApplicationUser>
{
    public const string CommonPasswordCode = "CommonPassword";
    public const string ContainsEmailCode = "PasswordContainsEmail";

    private const int MinContextLength = 4;
    private static readonly Lazy<HashSet<string>> CommonPasswords = new(Load);

    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Task.FromResult(IdentityResult.Success);
        }

        var normalized = password.ToLowerInvariant();
        if (CommonPasswords.Value.Contains(normalized))
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = CommonPasswordCode,
                Description = "Esta senha é muito comum e fácil de adivinhar. Escolha outra.",
            }));
        }

        var emailLocalPart = user.Email?.Split('@')[0];
        if (emailLocalPart is { Length: >= MinContextLength } && normalized.Contains(emailLocalPart.ToLowerInvariant(), StringComparison.Ordinal))
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = ContainsEmailCode,
                Description = "A senha não pode conter o seu e-mail.",
            }));
        }

        return Task.FromResult(IdentityResult.Success);
    }

    private static HashSet<string> Load()
    {
        var assembly = typeof(CommonPasswordValidator).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith("common-passwords.txt", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);

        var set = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && !line.StartsWith('#'))
            {
                set.Add(line);
            }
        }

        return set;
    }
}
