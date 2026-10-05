using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Transactions;

public sealed record SplitPart(Guid CategoryId, decimal Amount);

/// <summary>
/// FIN-033: divide o lançamento entre categorias (a soma precisa ser exatamente o total). Lista vazia desfaz a
/// divisão. Mesmas regras de quem pode alterar o lançamento.
/// </summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record SplitTransactionCommand(Guid TransactionId, IReadOnlyList<SplitPart> Parts) : ICommand<Result>;

public sealed class SplitTransactionValidator : AbstractValidator<SplitTransactionCommand>
{
    public SplitTransactionValidator()
    {
        RuleFor(x => x.Parts).NotNull();
        RuleForEach(x => x.Parts).ChildRules(part =>
        {
            part.RuleFor(p => p.CategoryId).NotEmpty().WithMessage("Escolha a categoria de cada parte.");
            part.RuleFor(p => p.Amount).GreaterThan(0m).WithMessage("Cada parte precisa de valor maior que zero.");
        });
    }
}

public sealed class SplitTransactionHandler(IAppDbContext db, TransactionSupport support, IAuditService audit) : ICommandHandler<SplitTransactionCommand, Result>
{
    public async Task<Result> Handle(SplitTransactionCommand command, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().Include(t => t.Splits).SingleOrDefaultAsync(t => t.Id == command.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return TransactionErrors.NotFound;
        }

        var allowed = await support.EnsureCanModifyAsync(transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        foreach (var categoryId in command.Parts.Select(p => p.CategoryId).Distinct())
        {
            var category = await support.EnsureCategoryAsync(categoryId, transaction.Type, cancellationToken);
            if (category.IsFailure)
            {
                return category;
            }
        }

        var split = transaction.SetSplit([.. command.Parts.Select(p => (p.CategoryId, p.Amount))]);
        if (split.IsFailure)
        {
            return split;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(command.Parts.Count == 0 ? "ledger.transaction.split-removed" : "ledger.transaction.split", nameof(Transaction), transaction.Id,
            new Dictionary<string, string> { ["parts"] = command.Parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        return Result.Success();
    }
}
