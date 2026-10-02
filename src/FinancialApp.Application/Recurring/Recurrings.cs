using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Recurring;

/// <summary>Modelo e regra de uma recorrência (entrada de criação e de edição).</summary>
public sealed record RecurringFields(
    TransactionType Type,
    string Description,
    decimal Amount,
    bool IsEstimatedAmount,
    Guid CategoryId,
    Guid? AccountId,
    Guid? CreditCardId,
    RecurrenceFrequency Frequency,
    int Interval,
    DateOnly StartDate,
    DateOnly? EndDate = null,
    int? MaxOccurrences = null,
    RecurrenceUnit? CustomUnit = null)
{
    public RecurrenceRule Rule => new(Frequency, Interval, StartDate, EndDate, MaxOccurrences, CustomUnit);
}

public sealed record RecurringView(
    Guid Id,
    TransactionType Type,
    string Description,
    decimal Amount,
    bool IsEstimatedAmount,
    Guid CategoryId,
    string? CategoryName,
    Guid? AccountId,
    Guid? CreditCardId,
    string? SourceName,
    RecurrenceFrequency Frequency,
    int Interval,
    RecurrenceUnit? CustomUnit,
    DateOnly StartDate,
    DateOnly? EndDate,
    int? MaxOccurrences,
    string Schedule,
    RecurringStatus Status,
    IReadOnlyList<DateOnly> NextOccurrences);

/// <summary>Recorrências e totais do mês corrente (ocorrências do mês das séries ativas, inclusive virtuais).</summary>
public sealed record RecurringOverview(IReadOnlyList<RecurringView> Items, decimal MonthlyIncome, decimal MonthlyExpense, DateOnly Today, bool CanManage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetRecurringsQuery(bool IncludeEnded = false) : IQuery<Result<RecurringOverview>>;

/// <summary>FIN-049: cria e materializa na hora até o horizonte.</summary>
[RequiresPermission(Permission.RecurringManage)]
public sealed record CreateRecurringCommand(RecurringFields Fields) : ICommand<Result<Guid>>;

/// <summary>BR-REC-008 ("todas"): pendentes não-exceção são refeitas; pagas e canceladas ficam como estão.</summary>
[RequiresPermission(Permission.RecurringManage)]
public sealed record UpdateRecurringCommand(Guid RecurringId, RecurringFields Fields) : ICommand<Result>;

/// <summary>
/// BR-REC-007 / FIN-051 ("esta e as seguintes"): encerra a série na véspera de <c>FromDate</c> e cria outra a
/// partir dela com os novos valores (frequência mantida). Devolve o id da nova série.
/// </summary>
[RequiresPermission(Permission.RecurringManage)]
public sealed record UpdateRecurringFromCommand(Guid RecurringId, DateOnly FromDate, string Description, decimal Amount, Guid CategoryId, Guid? AccountId, Guid? CreditCardId, bool IsEstimatedAmount) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.RecurringManage)]
public sealed record PauseRecurringCommand(Guid RecurringId) : ICommand<Result>;

[RequiresPermission(Permission.RecurringManage)]
public sealed record ResumeRecurringCommand(Guid RecurringId) : ICommand<Result>;

/// <summary>FIN-052: encerra na data; pendentes depois dela são canceladas (ficam no histórico, sem efeito).</summary>
[RequiresPermission(Permission.RecurringManage)]
public sealed record EndRecurringCommand(Guid RecurringId, DateOnly EndDate) : ICommand<Result>;

/// <summary>BR-REC-010: remove pendentes futuras não-exceção; mantém as pagas.</summary>
[RequiresPermission(Permission.RecurringManage)]
public sealed record DeleteRecurringCommand(Guid RecurringId) : ICommand<Result>;

/// <summary>BR-REC-009: pular uma ocorrência = ela fica como cancelada.</summary>
[RequiresPermission(Permission.RecurringManage)]
public sealed record SkipOccurrenceCommand(Guid RecurringId, DateOnly OccurrenceDate) : ICommand<Result>;

public sealed class RecurringFieldsValidator : AbstractValidator<RecurringFields>
{
    public RecurringFieldsValidator()
    {
        RuleFor(x => x.Type).Must(t => t is TransactionType.Income or TransactionType.Expense).WithMessage("Escolha receita ou despesa.");
        RuleFor(x => x.Description).NotEmpty().WithMessage("Informe a descrição.").MaximumLength(Transaction.DescriptionMaxLength);
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Informe um valor maior que zero.")
            .Must(v => decimal.Round(v, 2) == v).WithMessage("Use no máximo 2 casas decimais.");
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Escolha a categoria.");
        RuleFor(x => x).Must(x => (x.AccountId is null) != (x.CreditCardId is null)).WithMessage("Escolha uma conta ou um cartão.");
        RuleFor(x => x.Rule).Must(r => r.Validate() is null).WithMessage(x => x.Rule.Validate() ?? string.Empty);
        RuleFor(x => x.MaxOccurrences).InclusiveBetween(1, 600).When(x => x.MaxOccurrences is not null).WithMessage("Ocorrências de 1 a 600.");
    }
}

public sealed class CreateRecurringValidator : AbstractValidator<CreateRecurringCommand>
{
    public CreateRecurringValidator() => RuleFor(x => x.Fields).SetValidator(new RecurringFieldsValidator());
}

public sealed class UpdateRecurringValidator : AbstractValidator<UpdateRecurringCommand>
{
    public UpdateRecurringValidator() => RuleFor(x => x.Fields).SetValidator(new RecurringFieldsValidator());
}

public sealed class RecurringQueryHandler(IAppDbContext db, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetRecurringsQuery, Result<RecurringOverview>>
{
    private static readonly RecurrenceEngine Engine = new();

    public async Task<Result<RecurringOverview>> Handle(GetRecurringsQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var items = await db.Set<RecurringTransaction>().AsNoTracking()
            .Where(r => query.IncludeEnded || r.Status != RecurringStatus.Ended)
            .OrderBy(r => r.Status).ThenBy(r => r.Description)
            .ToListAsync(cancellationToken);
        var categories = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var accounts = await db.Set<Account>().AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);
        var cards = await db.Set<CreditCard>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        decimal income = 0m, expense = 0m;
        var views = new List<RecurringView>();
        foreach (var r in items)
        {
            // Defesa: série com regra inválida (dado antigo) não derruba a tela; só não projeta.
            var active = r.Status == RecurringStatus.Active && r.Rule.Validate() is null;
            var next = active
                ? Engine.Calculate(new RecurrenceInput(r.WorkspaceId, today, r.Amount.Currency, r.Rule, today, today.AddYears(2))).Value.Take(3).Select(o => o.Date).ToList()
                : [];
            if (active)
            {
                var inMonth = Engine.Calculate(new RecurrenceInput(r.WorkspaceId, today, r.Amount.Currency, r.Rule, monthStart, monthEnd)).Value.Count;
                if (r.Type == TransactionType.Income)
                {
                    income += inMonth * r.Amount.Amount;
                }
                else
                {
                    expense += inMonth * r.Amount.Amount;
                }
            }

            views.Add(new RecurringView(
                r.Id,
                r.Type,
                r.Description,
                r.Amount.Amount,
                r.IsEstimatedAmount,
                r.CategoryId,
                categories.GetValueOrDefault(r.CategoryId),
                r.AccountId,
                r.CreditCardId,
                r.AccountId is { } a ? accounts.GetValueOrDefault(a) : r.CreditCardId is { } c ? cards.GetValueOrDefault(c) : null,
                r.Frequency,
                r.Interval,
                r.CustomUnit,
                r.StartDate,
                r.EndDate,
                r.MaxOccurrences,
                RecurrenceEngine.Describe(r.Rule),
                r.Status,
                next));
        }

        var canManage = membership.Role is { } role && RolePermissions.Allows(role, Permission.RecurringManage);
        return new RecurringOverview(views, income, expense, today, canManage);
    }
}

public sealed class RecurringCommandHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    TransactionSupport support,
    RecurringMaterializer materializer,
    WorkspaceClock workspaceClock,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<CreateRecurringCommand, Result<Guid>>,
      ICommandHandler<UpdateRecurringCommand, Result>,
      ICommandHandler<UpdateRecurringFromCommand, Result<Guid>>,
      ICommandHandler<PauseRecurringCommand, Result>,
      ICommandHandler<ResumeRecurringCommand, Result>,
      ICommandHandler<EndRecurringCommand, Result>,
      ICommandHandler<DeleteRecurringCommand, Result>,
      ICommandHandler<SkipOccurrenceCommand, Result>
{
    private const string Entity = nameof(RecurringTransaction);

    public async Task<Result<Guid>> Handle(CreateRecurringCommand command, CancellationToken cancellationToken)
    {
        var f = command.Fields;
        var checks = await CheckAsync(f.Type, f.CategoryId, f.AccountId, f.CreditCardId, cancellationToken);
        if (checks.IsFailure)
        {
            return checks.Error;
        }

        var responsible = await support.ResolveResponsibleAsync(null, cancellationToken);
        var created = RecurringTransaction.Create(tenant.WorkspaceId, f.Type, f.Description, f.Amount, f.IsEstimatedAmount, f.CategoryId, f.AccountId, f.CreditCardId, responsible.Value, f.Rule);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<RecurringTransaction>().Add(created.Value);
        await materializer.MaterializeAsync(created.Value, await workspaceClock.TodayAsync(cancellationToken), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.created", Entity, created.Value.Id), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateRecurringCommand command, CancellationToken cancellationToken)
    {
        var recurring = await FindAsync(command.RecurringId, cancellationToken);
        if (recurring is null)
        {
            return RecurringErrors.NotFound;
        }

        var f = command.Fields;
        var checks = await CheckAsync(f.Type, f.CategoryId, f.AccountId, f.CreditCardId, cancellationToken);
        if (checks.IsFailure)
        {
            return checks;
        }

        var updated = recurring.Update(f.Type, f.Description, f.Amount, f.IsEstimatedAmount, f.CategoryId, f.AccountId, f.CreditCardId, f.Rule);
        if (updated.IsFailure)
        {
            return updated;
        }

        // Todas as pendentes não-exceção são refeitas pela regra nova; pagas, canceladas e exceções ficam
        // (o materializador pula datas que já têm lançamento).
        var now = clock.GetUtcNow();
        var oldestRemoved = await materializer.RemovePendingAsync(recurring.Id, DateOnly.MinValue, now, cancellationToken);
        var today = await workspaceClock.TodayAsync(cancellationToken);
        recurring.RewindTo(Min(oldestRemoved, recurring.StartDate > today ? recurring.StartDate : today));
        await materializer.MaterializeAsync(recurring, today, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.updated", Entity, recurring.Id, new Dictionary<string, string> { ["scope"] = "all" }), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<Guid>> Handle(UpdateRecurringFromCommand command, CancellationToken cancellationToken)
    {
        var old = await FindAsync(command.RecurringId, cancellationToken);
        if (old is null)
        {
            return RecurringErrors.NotFound;
        }

        if (old.Status == RecurringStatus.Ended)
        {
            return RecurringErrors.Ended;
        }

        var checks = await CheckAsync(old.Type, command.CategoryId, command.AccountId, command.CreditCardId, cancellationToken);
        if (checks.IsFailure)
        {
            return checks.Error;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var oldRule = old.Rule;
        int? remaining = oldRule.MaxOccurrences is { } max ? max - RecurrenceEngine.CountBefore(oldRule, command.FromDate) : null;
        if (remaining is <= 0)
        {
            return RecurringErrors.InvalidRule("A série já terminou antes dessa data.");
        }

        var newRule = oldRule with { StartDate = command.FromDate, MaxOccurrences = remaining };
        var responsible = old.ResponsibleMemberId;
        var created = RecurringTransaction.Create(tenant.WorkspaceId, old.Type, command.Description, command.Amount, command.IsEstimatedAmount, command.CategoryId, command.AccountId, command.CreditCardId, responsible, newRule);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var now = clock.GetUtcNow();
        await materializer.RemovePendingAsync(old.Id, command.FromDate, now, cancellationToken);
        var ended = old.End(command.FromDate.AddDays(-1), today);
        if (ended.IsFailure)
        {
            return ended.Error;
        }

        db.Set<RecurringTransaction>().Add(created.Value);
        await materializer.MaterializeAsync(created.Value, today, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry("planning.recurring.split", Entity, old.Id, new Dictionary<string, string> { ["from"] = command.FromDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), ["newSeries"] = created.Value.Id.ToString() }),
            cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(PauseRecurringCommand command, CancellationToken cancellationToken)
    {
        var recurring = await FindAsync(command.RecurringId, cancellationToken);
        if (recurring is null)
        {
            return RecurringErrors.NotFound;
        }

        var paused = recurring.Pause();
        if (paused.IsFailure)
        {
            return paused;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        await materializer.RemovePendingAsync(recurring.Id, today, clock.GetUtcNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.paused", Entity, recurring.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(ResumeRecurringCommand command, CancellationToken cancellationToken)
    {
        var recurring = await FindAsync(command.RecurringId, cancellationToken);
        if (recurring is null)
        {
            return RecurringErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var resumed = recurring.Resume(today);
        if (resumed.IsFailure)
        {
            return resumed;
        }

        // Pausar removeu as pendentes a partir de hoje: rematerializa daí em diante, nunca para trás.
        recurring.RewindTo(today);
        await materializer.MaterializeAsync(recurring, today, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.resumed", Entity, recurring.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(EndRecurringCommand command, CancellationToken cancellationToken)
    {
        var recurring = await FindAsync(command.RecurringId, cancellationToken);
        if (recurring is null)
        {
            return RecurringErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var ended = recurring.End(command.EndDate, today);
        if (ended.IsFailure)
        {
            return ended;
        }

        var after = command.EndDate.AddDays(1);
        var pending = await db.Set<Transaction>()
            .Where(t => t.RecurringTransactionId == recurring.Id && t.Status == TransactionStatus.Pending && t.OccurrenceDate >= after)
            .ToListAsync(cancellationToken);
        foreach (var transaction in pending)
        {
            transaction.Cancel();
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.ended", Entity, recurring.Id, new Dictionary<string, string> { ["canceled"] = pending.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(DeleteRecurringCommand command, CancellationToken cancellationToken)
    {
        var recurring = await FindAsync(command.RecurringId, cancellationToken);
        if (recurring is null)
        {
            return RecurringErrors.NotFound;
        }

        var now = clock.GetUtcNow();
        await materializer.RemovePendingAsync(recurring.Id, await workspaceClock.TodayAsync(cancellationToken), now, cancellationToken);
        recurring.MarkDeleted(now);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.deleted", Entity, recurring.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(SkipOccurrenceCommand command, CancellationToken cancellationToken)
    {
        var recurring = await FindAsync(command.RecurringId, cancellationToken);
        if (recurring is null)
        {
            return RecurringErrors.NotFound;
        }

        var isOccurrence = new RecurrenceEngine().Calculate(new RecurrenceInput(recurring.WorkspaceId, command.OccurrenceDate, recurring.Amount.Currency, recurring.Rule, command.OccurrenceDate, command.OccurrenceDate)).Value.Count == 1;
        if (!isOccurrence)
        {
            return RecurringErrors.InvalidRule("Essa data não é uma ocorrência desta recorrência.");
        }

        var existing = await db.Set<Transaction>().SingleOrDefaultAsync(t => t.RecurringTransactionId == recurring.Id && t.OccurrenceDate == command.OccurrenceDate, cancellationToken);
        if (existing is not null)
        {
            if (existing.Status != TransactionStatus.Pending)
            {
                return TransactionErrors.AlreadyPaid;
            }

            existing.Cancel();
        }
        else if (recurring.AccountId is { } accountId)
        {
            // Futura ainda virtual: materializa já cancelada, para o job não criá-la depois.
            var skipped = Transaction.CreateOccurrence(recurring.WorkspaceId, recurring.Id, command.OccurrenceDate, recurring.Type, recurring.Description, recurring.Amount.Amount, accountId, recurring.CategoryId, recurring.ResponsibleMemberId).Value;
            skipped.Cancel();
            db.Set<Transaction>().Add(skipped);
        }
        else
        {
            return RecurringErrors.InvalidRule("No cartão, só dá para pular uma ocorrência já lançada (cancele-a em Lançamentos).");
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.recurring.skipped", Entity, recurring.Id), cancellationToken);
        return Result.Success();
    }

    private static DateOnly Min(DateOnly? a, DateOnly b) => a is { } value && value < b ? value : b;

    private async Task<Result> CheckAsync(TransactionType type, Guid categoryId, Guid? accountId, Guid? creditCardId, CancellationToken cancellationToken)
    {
        var category = await support.EnsureCategoryAsync(categoryId, type, cancellationToken);
        if (category.IsFailure)
        {
            return category;
        }

        if (accountId is { } account)
        {
            return await support.EnsureAccountAsync(account, cancellationToken);
        }

        if (creditCardId is { } card && type == TransactionType.Expense)
        {
            return await db.Set<CreditCard>().AnyAsync(c => c.Id == card && c.Status == CreditCardStatus.Active, cancellationToken)
                ? Result.Success()
                : CreditCardErrors.NotActive;
        }

        return RecurringErrors.InvalidSource;
    }

    private Task<RecurringTransaction?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Set<RecurringTransaction>().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
}
