namespace FinancialApp.Application.Common.Abstractions;

/// <summary>Reautenticação para operações irreversíveis (ex.: excluir espaço, BR-WS-009). A senha nunca é guardada nem logada.</summary>
public interface IPasswordVerifier
{
    Task<bool> VerifyAsync(Guid userId, string password, CancellationToken cancellationToken);
}
