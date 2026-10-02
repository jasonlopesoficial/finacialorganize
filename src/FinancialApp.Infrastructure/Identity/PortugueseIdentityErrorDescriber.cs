using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Infrastructure.Identity;

/// <summary>Mensagens do Identity em pt-BR. Erros de duplicidade nunca são exibidos no cadastro (resposta neutra).</summary>
public sealed class PortugueseIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DefaultError() => Error(nameof(DefaultError), "Ocorreu um erro. Tente novamente.");

    public override IdentityError ConcurrencyFailure() =>
        Error(nameof(ConcurrencyFailure), "Os dados foram alterados por outra operação. Recarregue e tente novamente.");

    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch), "Senha incorreta.");

    public override IdentityError InvalidToken() => Error(nameof(InvalidToken), "O link é inválido ou expirou.");

    public override IdentityError RecoveryCodeRedemptionFailed() =>
        Error(nameof(RecoveryCodeRedemptionFailed), "Código de recuperação inválido.");

    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), "E-mail inválido.");

    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), "E-mail inválido.");

    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), "Este e-mail já está em uso.");

    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), "Este e-mail já está em uso.");

    public override IdentityError UserAlreadyHasPassword() => Error(nameof(UserAlreadyHasPassword), "O usuário já possui senha.");

    public override IdentityError UserLockoutNotEnabled() => Error(nameof(UserLockoutNotEnabled), "Bloqueio não habilitado para este usuário.");

    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), $"A senha deve ter pelo menos {length} caracteres.");

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Error(nameof(PasswordRequiresUniqueChars), $"A senha deve ter pelo menos {uniqueChars} caracteres diferentes.");

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}
