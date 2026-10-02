namespace FinancialApp.Domain.Common;

/// <summary>Metadados de criação/alteração preenchidos pela infraestrutura, nunca pelo usuário.</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; }

    Guid? CreatedByUserId { get; }

    DateTimeOffset? UpdatedAt { get; }

    Guid? UpdatedByUserId { get; }
}
