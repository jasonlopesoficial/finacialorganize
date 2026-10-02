namespace FinancialApp.Domain.Common;

/// <summary>Exclusão lógica para preservar consistência histórica (docs/09-database-design.md).</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; }

    DateTimeOffset? DeletedAt { get; }

    void MarkDeleted(DateTimeOffset deletedAt);
}
