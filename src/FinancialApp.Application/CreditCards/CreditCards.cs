using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.CreditCards;

// ---------- Leitura ----------

public sealed record CreditCardView(
    Guid Id,
    string Name,
    CardBrand Brand,
    string? Last4,
    string Color,
    decimal CreditLimit,
    decimal Used,
    decimal Available,
    int UsagePercent,
    int ClosingDay,
    int DueDay,
    bool ClosingDayPurchaseGoesToNextInvoice,
    Guid? PaymentAccountId,
    CreditCardStatus Status,
    InvoiceView CurrentInvoice);

public sealed record CreditCardsOverview(IReadOnlyList<CreditCardView> Cards, DateOnly Today, bool CanManage, bool CanWrite);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetCreditCardsQuery(bool IncludeArchived = false) : IQuery<Result<CreditCardsOverview>>;

/// <summary>FIN-040: faturas anteriores em aberto, a atual e as próximas 12 com totais previstos.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetCardInvoicesQuery(Guid CreditCardId, int MonthsBack = 3, int MonthsAhead = 12) : IQuery<Result<CardInvoicesView>>;

public sealed record CardInvoicesView(CreditCardView Card, IReadOnlyList<InvoiceView> Invoices);

public sealed class CreditCardQueryHandlers(IAppDbContext db, InvoiceLedger ledger, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetCreditCardsQuery, Result<CreditCardsOverview>>, IQueryHandler<GetCardInvoicesQuery, Result<CardInvoicesView>>
{
    public async Task<Result<CreditCardsOverview>> Handle(GetCreditCardsQuery query, CancellationToken cancellationToken)
    {
        var cards = await db.Set<CreditCard>().AsNoTracking()
            .Where(c => query.IncludeArchived || c.Status == CreditCardStatus.Active)
            .OrderBy(c => c.Status).ThenBy(c => c.Name)
            .ToListAsync(cancellationToken);
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var views = new List<CreditCardView>();
        foreach (var card in cards)
        {
            views.Add(await ViewAsync(card, today, cancellationToken));
        }

        var role = membership.Role;
        return new CreditCardsOverview(
            views,
            today,
            role is { } r && RolePermissions.Allows(r, Permission.AccountsManage),
            role is { } w && RolePermissions.Allows(w, Permission.TransactionsWrite));
    }

    public async Task<Result<CardInvoicesView>> Handle(GetCardInvoicesQuery query, CancellationToken cancellationToken)
    {
        var card = await db.Set<CreditCard>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == query.CreditCardId, cancellationToken);
        if (card is null)
        {
            return CreditCardErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
        var invoices = await ledger.InvoicesAsync(card, today, current.ReferenceMonth.AddMonths(-Math.Clamp(query.MonthsBack, 0, 24)), Math.Clamp(query.MonthsBack, 0, 24) + Math.Clamp(query.MonthsAhead, 0, 24), cancellationToken);

        // Faturas passadas só aparecem se tiveram movimento (lista limpa).
        var visible = invoices.Where(i => i.ReferenceMonth >= current.ReferenceMonth || i.Total != 0m || i.Payments != 0m).ToList();
        return new CardInvoicesView(await ViewAsync(card, today, cancellationToken), visible);
    }

    private async Task<CreditCardView> ViewAsync(CreditCard card, DateOnly today, CancellationToken cancellationToken)
    {
        var usage = (await ledger.UsageAsync([card], cancellationToken))[card.Id];
        var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
        var invoice = (await ledger.InvoicesAsync(card, today, current.ReferenceMonth, 0, cancellationToken)).Single();
        var percent = card.CreditLimit.Amount == 0m ? (usage.Used > 0m ? 100 : 0) : (int)Math.Round(usage.Used / card.CreditLimit.Amount * 100m, MidpointRounding.AwayFromZero);
        return new CreditCardView(
            card.Id,
            card.Name,
            card.Brand,
            card.Last4,
            card.Color,
            card.CreditLimit.Amount,
            usage.Used,
            usage.Available,
            Math.Max(percent, 0),
            card.ClosingDay,
            card.DueDay,
            card.ClosingDayPurchaseGoesToNextInvoice,
            card.PaymentAccountId,
            card.Status,
            invoice);
    }
}

// ---------- Cadastro do cartão ----------

[RequiresPermission(Permission.AccountsManage)]
public sealed record CreateCreditCardCommand(
    string Name,
    CardBrand Brand,
    decimal CreditLimit,
    int ClosingDay,
    int DueDay,
    Guid? PaymentAccountId = null,
    string? Last4 = null,
    string? Color = null,
    bool ClosingDayPurchaseGoesToNextInvoice = true) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record UpdateCreditCardCommand(
    Guid CreditCardId,
    string Name,
    CardBrand Brand,
    decimal CreditLimit,
    int ClosingDay,
    int DueDay,
    Guid? PaymentAccountId = null,
    string? Last4 = null,
    string? Color = null,
    bool ClosingDayPurchaseGoesToNextInvoice = true) : ICommand<Result>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record ArchiveCreditCardCommand(Guid CreditCardId) : ICommand<Result>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record UnarchiveCreditCardCommand(Guid CreditCardId) : ICommand<Result>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record DeleteCreditCardCommand(Guid CreditCardId) : ICommand<Result>;

public sealed class CreateCreditCardValidator : AbstractValidator<CreateCreditCardCommand>
{
    public CreateCreditCardValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome do cartão.").MaximumLength(CreditCard.NameMaxLength);
        RuleFor(x => x.ClosingDay).InclusiveBetween(1, 31).WithMessage("Dia de fechamento de 1 a 31.");
        RuleFor(x => x.DueDay).InclusiveBetween(1, 31).WithMessage("Dia de vencimento de 1 a 31.");
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0m).WithMessage("O limite não pode ser negativo.");
    }
}

public sealed class UpdateCreditCardValidator : AbstractValidator<UpdateCreditCardCommand>
{
    public UpdateCreditCardValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome do cartão.").MaximumLength(CreditCard.NameMaxLength);
        RuleFor(x => x.ClosingDay).InclusiveBetween(1, 31).WithMessage("Dia de fechamento de 1 a 31.");
        RuleFor(x => x.DueDay).InclusiveBetween(1, 31).WithMessage("Dia de vencimento de 1 a 31.");
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0m).WithMessage("O limite não pode ser negativo.");
    }
}

public sealed class CreditCardCommandHandlers(IAppDbContext db, ITenantContext tenant, IAuditService audit, TimeProvider clock)
    : ICommandHandler<CreateCreditCardCommand, Result<Guid>>,
      ICommandHandler<UpdateCreditCardCommand, Result>,
      ICommandHandler<ArchiveCreditCardCommand, Result>,
      ICommandHandler<UnarchiveCreditCardCommand, Result>,
      ICommandHandler<DeleteCreditCardCommand, Result>
{
    public async Task<Result<Guid>> Handle(CreateCreditCardCommand command, CancellationToken cancellationToken)
    {
        var account = await EnsurePaymentAccountAsync(command.PaymentAccountId, cancellationToken);
        if (account.IsFailure)
        {
            return account.Error;
        }

        var created = CreditCard.Create(tenant.WorkspaceId, command.Name, command.Brand, command.CreditLimit, command.ClosingDay, command.DueDay, command.PaymentAccountId, command.Last4, command.Color, command.ClosingDayPurchaseGoesToNextInvoice);
        if (created.IsFailure)
        {
            return created.Error;
        }

        if (await IsDuplicateAsync(created.Value.Name, null, cancellationToken))
        {
            return CreditCardErrors.DuplicateName;
        }

        db.Set<CreditCard>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("cards.credit-card.created", nameof(CreditCard), created.Value.Id), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateCreditCardCommand command, CancellationToken cancellationToken)
    {
        var card = await db.Set<CreditCard>().SingleOrDefaultAsync(c => c.Id == command.CreditCardId, cancellationToken);
        if (card is null)
        {
            return CreditCardErrors.NotFound;
        }

        var account = await EnsurePaymentAccountAsync(command.PaymentAccountId, cancellationToken);
        if (account.IsFailure)
        {
            return account;
        }

        var updated = card.Update(command.Name, command.Brand, command.CreditLimit, command.ClosingDay, command.DueDay, command.PaymentAccountId, command.Last4, command.Color, command.ClosingDayPurchaseGoesToNextInvoice);
        if (updated.IsFailure)
        {
            return updated;
        }

        if (await IsDuplicateAsync(card.Name, card.Id, cancellationToken))
        {
            return CreditCardErrors.DuplicateName;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("cards.credit-card.updated", nameof(CreditCard), card.Id), cancellationToken);
        return Result.Success();
    }

    public Task<Result> Handle(ArchiveCreditCardCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(command.CreditCardId, c => c.Archive(), "cards.credit-card.archived", cancellationToken);

    public Task<Result> Handle(UnarchiveCreditCardCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(command.CreditCardId, c => c.Unarchive(), "cards.credit-card.unarchived", cancellationToken);

    public async Task<Result> Handle(DeleteCreditCardCommand command, CancellationToken cancellationToken)
    {
        var hasTransactions = await db.Set<Transaction>().AnyAsync(t => t.CreditCardId == command.CreditCardId, cancellationToken);
        var now = clock.GetUtcNow();
        return await ChangeAsync(
            command.CreditCardId,
            c =>
            {
                if (hasTransactions)
                {
                    return CreditCardErrors.HasTransactions;
                }

                c.MarkDeleted(now);
                return Result.Success();
            },
            "cards.credit-card.deleted",
            cancellationToken);
    }

    private async Task<Result> ChangeAsync(Guid id, Func<CreditCard, Result> change, string action, CancellationToken cancellationToken)
    {
        var card = await db.Set<CreditCard>().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (card is null)
        {
            return CreditCardErrors.NotFound;
        }

        var result = change(card);
        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(action, nameof(CreditCard), card.Id), cancellationToken);
        return Result.Success();
    }

    private async Task<Result> EnsurePaymentAccountAsync(Guid? accountId, CancellationToken cancellationToken) =>
        accountId is null || await db.Set<Account>().AnyAsync(a => a.Id == accountId && a.Status == AccountStatus.Active, cancellationToken)
            ? Result.Success()
            : TransactionErrors.AccountNotFound;

    private Task<bool> IsDuplicateAsync(string name, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.ToLower();
        return db.Set<CreditCard>().AnyAsync(c => c.Name.ToLower() == lower && c.Id != exceptId, cancellationToken);
    }
}

// ---------- Compras e pagamento de fatura ----------

/// <summary>FIN-038/039: compra à vista (1x) ou parcelada (2–24x) no cartão.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record CreateCardPurchaseCommand(
    Guid CreditCardId,
    string Description,
    decimal Amount,
    DateOnly Date,
    Guid CategoryId,
    int Installments = 1,
    IReadOnlyList<string>? Tags = null,
    string? Notes = null,
    Guid? ResponsibleMemberId = null) : ICommand<Result<Guid>>;

/// <summary>Edição de compra no cartão (parcela: só descrição, categoria, etiquetas e observações).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record UpdateCardPurchaseCommand(
    Guid TransactionId,
    string Description,
    decimal Amount,
    DateOnly Date,
    Guid CategoryId,
    IReadOnlyList<string>? Tags = null,
    string? Notes = null,
    Guid? ResponsibleMemberId = null) : ICommand<Result>;

/// <summary>FIN-041: pagamento total ou parcial da fatura do mês de referência, a partir de uma conta.</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record PayInvoiceCommand(Guid CreditCardId, DateOnly ReferenceMonth, Guid AccountId, decimal Amount, DateOnly? Date = null) : ICommand<Result<Guid>>;

public sealed class CreateCardPurchaseValidator : AbstractValidator<CreateCardPurchaseCommand>
{
    public const int MaxCardInstallments = 24;

    public CreateCardPurchaseValidator()
    {
        RuleFor(x => x.Description).NotEmpty().WithMessage("Informe a descrição.").MaximumLength(Transaction.DescriptionMaxLength);
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Informe um valor maior que zero.")
            .Must(v => decimal.Round(v, 2) == v).WithMessage("Use no máximo 2 casas decimais.");
        RuleFor(x => x.Installments).InclusiveBetween(1, MaxCardInstallments).WithMessage($"Parcelas de 1 a {MaxCardInstallments}.");
        RuleFor(x => x.Date).NotEqual(default(DateOnly)).WithMessage("Informe a data da compra.");
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Escolha a categoria.");
    }
}

public sealed class PayInvoiceValidator : AbstractValidator<PayInvoiceCommand>
{
    public PayInvoiceValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Informe um valor maior que zero.")
            .Must(v => decimal.Round(v, 2) == v).WithMessage("Use no máximo 2 casas decimais.");
        RuleFor(x => x.ReferenceMonth.Day).Equal(1).WithMessage("Mês de referência inválido.");
        RuleFor(x => x.AccountId).NotEmpty().WithMessage("Escolha a conta de pagamento.");
    }
}

public sealed class CardPurchaseHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    TransactionSupport support,
    InvoiceLedger ledger,
    WorkspaceClock workspaceClock,
    IAuditService audit)
    : ICommandHandler<CreateCardPurchaseCommand, Result<Guid>>,
      ICommandHandler<UpdateCardPurchaseCommand, Result>,
      ICommandHandler<PayInvoiceCommand, Result<Guid>>
{
    private static readonly InstallmentEngine Engine = new();

    public async Task<Result<Guid>> Handle(CreateCardPurchaseCommand command, CancellationToken cancellationToken)
    {
        var card = await ActiveCardAsync(command.CreditCardId, cancellationToken);
        if (card is null)
        {
            return CreditCardErrors.NotActive;
        }

        var category = await support.EnsureCategoryAsync(command.CategoryId, TransactionType.Expense, cancellationToken);
        if (category.IsFailure)
        {
            return category.Error;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        if (command.Date > today)
        {
            return Error.Validation("CreditCard.PurchaseInFuture", "A data da compra não pode estar no futuro.");
        }

        var responsible = await support.ResolveResponsibleAsync(command.ResponsibleMemberId, cancellationToken);
        if (responsible.IsFailure)
        {
            return responsible.Error;
        }

        var tags = await support.ResolveTagsAsync(command.Tags, cancellationToken);
        if (tags.IsFailure)
        {
            return tags.Error;
        }

        IReadOnlyList<InstallmentLine> lines;
        try
        {
            lines = Engine.Calculate(new InstallmentInput(tenant.WorkspaceId, today, Money.DefaultCurrency, command.Amount, command.Installments, command.Date, Card: card.Cycle)).Value;
        }
        catch (ArgumentException)
        {
            return CreditCardErrors.InvalidInstallments;
        }

        InstallmentPlan? plan = null;
        if (lines.Count > 1)
        {
            plan = InstallmentPlan.ForCard(tenant.WorkspaceId, card.Id, command.CategoryId, TextNormalizer.CollapseSpaces(command.Description), command.Amount, lines, command.Date, InstallmentEngine.CurrentVersion.ToString());
            db.Set<InstallmentPlan>().Add(plan);
        }

        Transaction? first = null;
        foreach (var line in lines)
        {
            var invoice = await ledger.GetOrOpenAsync(card, line.Invoice!, cancellationToken);
            var competence = plan is null ? command.Date : line.CompetenceDate;
            var created = Transaction.CreateCardPurchase(tenant.WorkspaceId, card.Id, invoice.Id, command.Description, line.Amount, command.Date, competence, command.CategoryId, responsible.Value, command.Notes, plan?.Id, plan is null ? null : line.Number);
            if (created.IsFailure)
            {
                return created.Error;
            }

            created.Value.SetTags([.. tags.Value]);
            db.Set<Transaction>().Add(created.Value);
            first ??= created.Value;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry("cards.purchase.created", plan is null ? nameof(Transaction) : nameof(InstallmentPlan), plan?.Id ?? first!.Id, new Dictionary<string, string> { ["installments"] = lines.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }),
            cancellationToken);
        return plan?.Id ?? first!.Id;
    }

    public async Task<Result> Handle(UpdateCardPurchaseCommand command, CancellationToken cancellationToken)
    {
        var transaction = await db.Set<Transaction>().Include(t => t.Tags).Include(t => t.Splits).Include(t => t.Shares).SingleOrDefaultAsync(t => t.Id == command.TransactionId, cancellationToken);
        if (transaction is null || transaction.CreditCardId is null)
        {
            return TransactionErrors.NotFound;
        }

        var allowed = await support.EnsureCanModifyAsync(transaction, cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var category = await support.EnsureCategoryAsync(command.CategoryId, TransactionType.Expense, cancellationToken);
        if (category.IsFailure)
        {
            return category;
        }

        var card = await db.Set<CreditCard>().SingleAsync(c => c.Id == transaction.CreditCardId, cancellationToken);
        var invoiceId = transaction.CreditCardInvoiceId!.Value;
        var competence = transaction.CompetenceDate;
        if (transaction.InstallmentPlanId is null && command.Date != transaction.Date)
        {
            if (command.Date > await workspaceClock.TodayAsync(cancellationToken))
            {
                return Error.Validation("CreditCard.PurchaseInFuture", "A data da compra não pode estar no futuro.");
            }

            invoiceId = (await ledger.GetOrOpenAsync(card, InvoiceCycleCalculator.InvoiceFor(command.Date, card.Cycle), cancellationToken)).Id;
            competence = command.Date;
        }

        var updated = transaction.UpdateCardPurchase(command.Description, command.Amount, command.Date, competence, invoiceId, command.CategoryId, command.Notes);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (command.ResponsibleMemberId is not null)
        {
            var responsible = await support.ResolveResponsibleAsync(command.ResponsibleMemberId, cancellationToken);
            if (responsible.IsFailure)
            {
                return responsible.Error;
            }

            transaction.ChangeResponsible(responsible.Value!.Value);
        }

        transaction.MarkRecurrenceException();

        if (command.Tags is not null)
        {
            var tags = await support.ResolveTagsAsync(command.Tags, cancellationToken);
            if (tags.IsFailure)
            {
                return tags.Error;
            }

            transaction.SetTags([.. tags.Value]);
        }

        var saved = await support.SaveAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        await audit.RecordAsync(new AuditEntry("cards.purchase.updated", nameof(Transaction), transaction.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<Guid>> Handle(PayInvoiceCommand command, CancellationToken cancellationToken)
    {
        var card = await db.Set<CreditCard>().SingleOrDefaultAsync(c => c.Id == command.CreditCardId, cancellationToken);
        if (card is null)
        {
            return CreditCardErrors.NotFound;
        }

        var account = await support.EnsureAccountAsync(command.AccountId, cancellationToken);
        if (account.IsFailure)
        {
            return account.Error;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var date = command.Date ?? today;
        if (date > today)
        {
            return TransactionErrors.PaidInFuture;
        }

        // A fatura pode ainda não existir (pagamento antecipado de mês sem compras vira crédito).
        var invoice = await db.Set<CreditCardInvoice>().SingleOrDefaultAsync(i => i.CreditCardId == card.Id && i.ReferenceMonth == command.ReferenceMonth, cancellationToken);
        if (invoice is null)
        {
            InvoiceDates dates;
            try
            {
                dates = InvoiceCycleCalculator.ForReferenceMonth(command.ReferenceMonth, card.Cycle);
            }
            catch (InvalidOperationException)
            {
                return CreditCardErrors.InvoiceNotFound;
            }

            invoice = await ledger.GetOrOpenAsync(card, dates, cancellationToken);
        }

        var responsible = await support.ResolveResponsibleAsync(null, cancellationToken);
        var payment = Transaction.CreateCardPayment(tenant.WorkspaceId, command.AccountId, card.Id, invoice.Id, command.Amount, date, responsible.Value);
        if (payment.IsFailure)
        {
            return payment.Error;
        }

        db.Set<Transaction>().Add(payment.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("cards.invoice.paid", nameof(CreditCardInvoice), invoice.Id), cancellationToken);
        return payment.Value.Id;
    }

    private Task<CreditCard?> ActiveCardAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<CreditCard>().SingleOrDefaultAsync(c => c.Id == id && c.Status == CreditCardStatus.Active, cancellationToken);
}
