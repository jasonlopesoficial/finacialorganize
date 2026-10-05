using System.Globalization;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Transactions;

/// <summary>FIN-025/026: receita ou despesa em conta. <c>Paid</c> = já aconteceu (data = pagamento).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record CreateTransactionCommand(
    TransactionType Type,
    string Description,
    decimal Amount,
    DateOnly Date,
    bool Paid,
    Guid AccountId,
    Guid CategoryId,
    DateOnly? CompetenceDate = null,
    Guid? ResponsibleMemberId = null,
    string? Notes = null,
    IReadOnlyList<string>? Tags = null) : ICommand<Result<Guid>>;

/// <summary>Edição de receita/despesa. Status muda por pagar/estornar/cancelar.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record UpdateTransactionCommand(
    Guid TransactionId,
    string Description,
    decimal Amount,
    DateOnly Date,
    Guid AccountId,
    Guid CategoryId,
    DateOnly? CompetenceDate = null,
    Guid? ResponsibleMemberId = null,
    string? Notes = null,
    IReadOnlyList<string>? Tags = null) : ICommand<Result>;

/// <summary>FIN-028: marca como paga (transferência: as duas pontas). Sem data = hoje.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record PayTransactionCommand(Guid TransactionId, DateOnly? PaidDate = null) : ICommand<Result>;

[RequiresPermission(Permission.TransactionsWrite)]
public sealed record UnpayTransactionCommand(Guid TransactionId) : ICommand<Result>;

[RequiresPermission(Permission.TransactionsWrite)]
public sealed record CancelTransactionCommand(Guid TransactionId) : ICommand<Result>;

/// <summary>Exclusão lógica (transferência: as duas pontas).</summary>
[RequiresPermission(Permission.TransactionsDelete)]
public sealed record DeleteTransactionCommand(Guid TransactionId) : ICommand<Result>;

/// <summary>FIN-027: transferência entre contas do workspace; não é receita nem despesa.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record CreateTransferCommand(
    Guid FromAccountId,
    Guid ToAccountId,
    decimal Amount,
    DateOnly Date,
    bool Paid,
    string? Description = null,
    string? Notes = null) : ICommand<Result<Guid>>;

/// <summary>Altera as duas pontas juntas, atomicamente (BR-TXN-009).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record UpdateTransferCommand(
    Guid TransferGroupId,
    Guid FromAccountId,
    Guid ToAccountId,
    decimal Amount,
    DateOnly Date,
    string? Description = null,
    string? Notes = null) : ICommand<Result>;

/// <summary>FIN-023, BR-ACC-007: informa o saldo real; a diferença vira lançamento pago hoje na categoria de sistema.</summary>
[RequiresPermission(Permission.AccountsManage)]
public sealed record AdjustAccountBalanceCommand(Guid AccountId, decimal ActualBalance) : ICommand<Result<Guid>>;

/// <summary>BR-CAT-008: excluir a etiqueta remove o vínculo dos lançamentos.</summary>
[RequiresPermission(Permission.TagsManage)]
public sealed record DeleteTagCommand(Guid TagId) : ICommand<Result>;

internal static class AmountRules
{
    public static IRuleBuilderOptions<T, decimal> ValidAmount<T>(this IRuleBuilder<T, decimal> rule) =>
        rule.GreaterThan(0m).WithMessage("Informe um valor maior que zero.")
            .LessThanOrEqualTo(Transaction.MaxAmount).WithMessage("Valor acima do limite permitido.")
            .Must(v => decimal.Round(v, 2) == v).WithMessage("Use no máximo 2 casas decimais.");
}

public sealed class CreateTransactionValidator : AbstractValidator<CreateTransactionCommand>
{
    public CreateTransactionValidator()
    {
        RuleFor(x => x.Type).Must(t => t is TransactionType.Income or TransactionType.Expense).WithMessage("Escolha receita ou despesa.");
        RuleFor(x => x.Description).NotEmpty().WithMessage("Informe a descrição.").MaximumLength(Transaction.DescriptionMaxLength);
        RuleFor(x => x.Amount).ValidAmount();
        RuleFor(x => x.Date).NotEqual(default(DateOnly)).WithMessage("Informe a data.");
        RuleFor(x => x.AccountId).NotEmpty().WithMessage("Escolha a conta.");
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Escolha a categoria.");
        RuleFor(x => x.Notes).MaximumLength(Transaction.NotesMaxLength);
        RuleFor(x => x.Tags).Must(t => t is null || t.Count <= Transaction.MaxTags).WithMessage($"Use no máximo {Transaction.MaxTags} etiquetas.");
    }
}

public sealed class UpdateTransactionValidator : AbstractValidator<UpdateTransactionCommand>
{
    public UpdateTransactionValidator()
    {
        RuleFor(x => x.Description).NotEmpty().WithMessage("Informe a descrição.").MaximumLength(Transaction.DescriptionMaxLength);
        RuleFor(x => x.Amount).ValidAmount();
        RuleFor(x => x.Date).NotEqual(default(DateOnly)).WithMessage("Informe a data.");
        RuleFor(x => x.AccountId).NotEmpty().WithMessage("Escolha a conta.");
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Escolha a categoria.");
        RuleFor(x => x.Notes).MaximumLength(Transaction.NotesMaxLength);
        RuleFor(x => x.Tags).Must(t => t is null || t.Count <= Transaction.MaxTags).WithMessage($"Use no máximo {Transaction.MaxTags} etiquetas.");
    }
}

public sealed class CreateTransferValidator : AbstractValidator<CreateTransferCommand>
{
    public CreateTransferValidator()
    {
        RuleFor(x => x.Amount).ValidAmount();
        RuleFor(x => x.Date).NotEqual(default(DateOnly)).WithMessage("Informe a data.");
        RuleFor(x => x.ToAccountId).NotEqual(x => x.FromAccountId).WithMessage("Escolha contas de origem e destino diferentes.");
        RuleFor(x => x.Description).MaximumLength(Transaction.DescriptionMaxLength);
    }
}

public sealed class UpdateTransferValidator : AbstractValidator<UpdateTransferCommand>
{
    public UpdateTransferValidator()
    {
        RuleFor(x => x.Amount).ValidAmount();
        RuleFor(x => x.Date).NotEqual(default(DateOnly)).WithMessage("Informe a data.");
        RuleFor(x => x.ToAccountId).NotEqual(x => x.FromAccountId).WithMessage("Escolha contas de origem e destino diferentes.");
        RuleFor(x => x.Description).MaximumLength(Transaction.DescriptionMaxLength);
    }
}

public sealed class TransactionCommandHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    TransactionSupport support,
    WorkspaceClock workspaceClock,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<CreateTransactionCommand, Result<Guid>>,
      ICommandHandler<UpdateTransactionCommand, Result>,
      ICommandHandler<PayTransactionCommand, Result>,
      ICommandHandler<UnpayTransactionCommand, Result>,
      ICommandHandler<CancelTransactionCommand, Result>,
      ICommandHandler<DeleteTransactionCommand, Result>,
      ICommandHandler<CreateTransferCommand, Result<Guid>>,
      ICommandHandler<UpdateTransferCommand, Result>,
      ICommandHandler<AdjustAccountBalanceCommand, Result<Guid>>,
      ICommandHandler<DeleteTagCommand, Result>
{
    private const string Entity = nameof(Transaction);

    public async Task<Result<Guid>> Handle(CreateTransactionCommand command, CancellationToken cancellationToken)
    {
        var checks = await CheckEntryAsync(command.Type, command.AccountId, command.CategoryId, command.Paid, command.Date, cancellationToken);
        if (checks.IsFailure)
        {
            return checks.Error;
        }

        var responsible = await support.ResolveResponsibleAsync(command.ResponsibleMemberId, cancellationToken);
        if (responsible.IsFailure)
        {
            return responsible.Error;
        }

        var created = Transaction.CreateEntry(
            tenant.WorkspaceId,
            command.Type,
            command.Description,
            command.Amount,
            command.Date,
            command.CompetenceDate,
            command.Paid ? TransactionStatus.Paid : TransactionStatus.Pending,
            command.AccountId,
            command.CategoryId,
            responsible.Value,
            command.Notes);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var tagged = await TagAsync(created.Value, command.Tags, cancellationToken);
        if (tagged.IsFailure)
        {
            return tagged.Error;
        }

        db.Set<Transaction>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("ledger.transaction.created", Entity, created.Value.Id, new Dictionary<string, string> { ["type"] = command.Type.ToString() }), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateTransactionCommand command, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().Include(t => t.Tags).Include(t => t.Splits).Include(t => t.Shares).SingleOrDefaultAsync(t => t.Id == command.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return TransactionErrors.NotFound;
        }

        var allowed = await support.EnsureCanModifyAsync(transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        if (transaction.IsTransfer)
        {
            return TransactionErrors.UseTransferOperation;
        }

        var checks = await CheckEntryAsync(transaction.Type, command.AccountId, command.CategoryId, transaction.Status == TransactionStatus.Paid, command.Date, cancellationToken);
        if (checks.IsFailure)
        {
            return checks;
        }

        var responsible = command.ResponsibleMemberId is null
            ? Result.Success(transaction.ResponsibleMemberId)
            : await support.ResolveResponsibleAsync(command.ResponsibleMemberId, cancellationToken);
        if (responsible.IsFailure)
        {
            return responsible.Error;
        }

        var updated = transaction.UpdateEntry(command.Description, command.Amount, command.Date, command.CompetenceDate, command.AccountId, command.CategoryId, responsible.Value, command.Notes);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        // BR-REC-006: ocorrência editada "somente esta" deixa de seguir a regra.
        transaction.MarkRecurrenceException();

        var tagged = await TagAsync(transaction, command.Tags, cancellationToken);
        if (tagged.IsFailure)
        {
            return tagged;
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry("ledger.transaction.updated", Entity, transaction.Id, ChangesMetadata(updated.Value)), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(PayTransactionCommand command, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var paidDate = command.PaidDate ?? today;
        if (paidDate > today)
        {
            return TransactionErrors.PaidInFuture;
        }

        return await ChangeAsync(command.TransactionId, t => t.Pay(paidDate), "ledger.transaction.paid", cancellationToken);
    }

    public Task<Result> Handle(UnpayTransactionCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(command.TransactionId, t => t.Unpay(), "ledger.transaction.unpaid", cancellationToken);

    public Task<Result> Handle(CancelTransactionCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(command.TransactionId, t => t.Cancel(), "ledger.transaction.canceled", cancellationToken);

    public async Task<Result> Handle(DeleteTransactionCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        // Compra parcelada: o plano sai junto com as parcelas.
        var planId = await db.Set<Transaction>().Where(t => t.Id == command.TransactionId).Select(t => t.InstallmentPlanId).SingleOrDefaultAsync(cancellationToken);
        if (planId is { } id && await db.Set<FinancialApp.Domain.CreditCards.InstallmentPlan>().SingleOrDefaultAsync(p => p.Id == id, cancellationToken) is { } plan)
        {
            plan.MarkDeleted(now);
        }

        return await ChangeAsync(
            command.TransactionId,
            t =>
            {
                t.MarkDeleted(now);
                return Result.Success();
            },
            "ledger.transaction.deleted",
            cancellationToken);
    }

    public async Task<Result<Guid>> Handle(CreateTransferCommand command, CancellationToken cancellationToken)
    {
        var accounts = await CheckTransferAsync(command.FromAccountId, command.ToAccountId, command.Paid, command.Date, cancellationToken);
        if (accounts.IsFailure)
        {
            return accounts.Error;
        }

        var responsible = await support.ResolveResponsibleAsync(null, cancellationToken);
        var created = Transaction.CreateTransfer(
            tenant.WorkspaceId,
            command.FromAccountId,
            command.ToAccountId,
            command.Amount,
            command.Date,
            command.Paid ? TransactionStatus.Paid : TransactionStatus.Pending,
            command.Description,
            responsible.Value,
            command.Notes);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Transaction>().AddRange(created.Value.Out, created.Value.In);
        await db.SaveChangesAsync(cancellationToken);
        var group = created.Value.Out.TransferGroupId!.Value;
        await audit.RecordAsync(new AuditEntry("ledger.transfer.created", Entity, group), cancellationToken);
        return group;
    }

    public async Task<Result> Handle(UpdateTransferCommand command, CancellationToken cancellationToken)
    {
        var legs = await db.Set<Transaction>().Where(t => t.TransferGroupId == command.TransferGroupId).ToListAsync(cancellationToken);
        if (legs.Count != 2)
        {
            return TransactionErrors.NotFound;
        }

        foreach (var leg in legs)
        {
            var allowed = await support.EnsureCanModifyAsync(leg, cancellationToken);
            if (allowed.IsFailure)
            {
                return allowed;
            }
        }

        var accounts = await CheckTransferAsync(command.FromAccountId, command.ToAccountId, legs[0].Status == TransactionStatus.Paid, command.Date, cancellationToken);
        if (accounts.IsFailure)
        {
            return accounts;
        }

        var changes = new List<FieldChange>();
        foreach (var leg in legs)
        {
            var accountId = leg.TransferDirection == TransferDirection.Out ? command.FromAccountId : command.ToAccountId;
            var updated = leg.UpdateTransferLeg(accountId, command.Amount, command.Date, command.Description, command.Notes);
            if (updated.IsFailure)
            {
                return updated.Error;
            }

            changes.AddRange(updated.Value.Where(c => changes.All(x => x.Field != c.Field)));
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry("ledger.transfer.updated", Entity, command.TransferGroupId, ChangesMetadata(changes)), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<Guid>> Handle(AdjustAccountBalanceCommand command, CancellationToken cancellationToken)
    {
        if (decimal.Round(command.ActualBalance, 2) != command.ActualBalance)
        {
            return Error.Validation("Account.InvalidBalance", "Use no máximo 2 casas decimais.");
        }

        var account = await db.Set<Account>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == command.AccountId && a.Status == AccountStatus.Active, cancellationToken);
        if (account is null)
        {
            return AccountErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        var current = AccountBalances.For(account, movements).Current;
        var difference = command.ActualBalance - current;
        if (difference == 0m)
        {
            return Error.Conflict("Account.BalanceAlreadyMatches", "O saldo calculado já é igual ao informado.");
        }

        var (type, key) = difference > 0
            ? (TransactionType.Income, DefaultCategories.BalanceAdjustmentIn)
            : (TransactionType.Expense, DefaultCategories.BalanceAdjustmentOut);
        var categoryId = await db.Set<Category>().Where(c => c.SystemKey == key).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken);
        if (categoryId is null)
        {
            return Error.Conflict("Account.AdjustmentCategoryMissing", "Categoria de sistema \"Ajuste de saldo\" ausente. Recrie as categorias sugeridas e tente de novo.");
        }

        var responsible = await support.ResolveResponsibleAsync(null, cancellationToken);
        var created = Transaction.CreateEntry(
            tenant.WorkspaceId,
            type,
            "Ajuste de saldo",
            Math.Abs(difference),
            today,
            null,
            TransactionStatus.Paid,
            account.Id,
            categoryId.Value,
            responsible.Value,
            $"Saldo calculado {current.ToString("0.00", CultureInfo.InvariantCulture)} → informado {command.ActualBalance.ToString("0.00", CultureInfo.InvariantCulture)}",
            TransactionSource.System);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Transaction>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry("ledger.account.balance-adjusted", nameof(Account), account.Id, new Dictionary<string, string>
            {
                ["before"] = current.ToString("0.00", CultureInfo.InvariantCulture),
                ["after"] = command.ActualBalance.ToString("0.00", CultureInfo.InvariantCulture),
            }),
            cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(DeleteTagCommand command, CancellationToken cancellationToken)
    {
        var tag = await db.Set<Tag>().SingleOrDefaultAsync(t => t.Id == command.TagId, cancellationToken);
        if (tag is null)
        {
            return Error.NotFound("Tag.NotFound", "Etiqueta não encontrada.");
        }

        var links = await db.Set<TransactionTag>().Where(l => l.TagId == tag.Id).ToListAsync(cancellationToken);
        db.Set<TransactionTag>().RemoveRange(links);
        db.Set<Tag>().Remove(tag);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("ledger.tag.deleted", nameof(Tag), tag.Id), cancellationToken);
        return Result.Success();
    }

    private async Task<Result> ChangeAsync(Guid transactionId, Func<Transaction, Result> change, string auditAction, CancellationToken cancellationToken)
    {
        var legs = await support.LoadWithPartnerAsync(transactionId, cancellationToken);
        if (legs.Count == 0)
        {
            return TransactionErrors.NotFound;
        }

        foreach (var leg in legs)
        {
            var allowed = await support.EnsureCanModifyAsync(leg, cancellationToken);
            if (allowed.IsFailure)
            {
                return allowed;
            }

            var result = change(leg);
            if (result.IsFailure)
            {
                return result;
            }
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry(auditAction, Entity, transactionId), cancellationToken);
        return Result.Success();
    }

    private async Task<Result> CheckEntryAsync(TransactionType type, Guid accountId, Guid categoryId, bool paid, DateOnly date, CancellationToken cancellationToken)
    {
        if (paid && date > await workspaceClock.TodayAsync(cancellationToken))
        {
            return TransactionErrors.PaidInFuture;
        }

        var account = await support.EnsureAccountAsync(accountId, cancellationToken);
        return account.IsFailure ? account : await support.EnsureCategoryAsync(categoryId, type, cancellationToken);
    }

    private async Task<Result> CheckTransferAsync(Guid from, Guid to, bool paid, DateOnly date, CancellationToken cancellationToken)
    {
        if (paid && date > await workspaceClock.TodayAsync(cancellationToken))
        {
            return TransactionErrors.PaidInFuture;
        }

        var origin = await support.EnsureAccountAsync(from, cancellationToken);
        return origin.IsFailure ? origin : await support.EnsureAccountAsync(to, cancellationToken);
    }

    private async Task<Result> TagAsync(Transaction transaction, IReadOnlyList<string>? names, CancellationToken cancellationToken)
    {
        if (names is null)
        {
            return Result.Success();
        }

        var tags = await support.ResolveTagsAsync(names, cancellationToken);
        return tags.IsFailure ? tags.Error : transaction.SetTags([.. tags.Value]);
    }

    private static Dictionary<string, string>? ChangesMetadata(IReadOnlyList<FieldChange> changes) =>
        changes.Count == 0 ? null : changes.SelectMany(c => new[] { ($"{c.Field}.before", c.Before), ($"{c.Field}.after", c.After) }).ToDictionary(p => p.Item1, p => p.Item2);
}
