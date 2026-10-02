using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Accounts;

// ---------- Leitura ----------

public sealed record AccountView(
    Guid Id,
    string Name,
    AccountType Type,
    decimal InitialBalance,
    DateOnly InitialBalanceDate,
    bool IncludeInTotal,
    string Color,
    string Icon,
    AccountStatus Status,
    decimal CurrentBalance,
    decimal ProjectedBalance);

/// <summary>
/// Lista de contas. Consolidados somam só contas ativas com <c>IncludeInTotal</c> (BR-ACC-008); o saldo previsto
/// vale até <c>ProjectedUntil</c>, o último dia do mês corrente (FIN-022). <c>Today</c> é o dia no fuso do workspace.
/// </summary>
public sealed record AccountsOverview(
    IReadOnlyList<AccountView> Accounts,
    decimal ConsolidatedCurrent,
    decimal ConsolidatedProjected,
    DateOnly ProjectedUntil,
    DateOnly Today,
    bool CanManage);

/// <summary>FIN-022: contas com saldo atual e previsto do mês, e o consolidado disponível.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetAccountsQuery(bool IncludeArchived = false) : IQuery<Result<AccountsOverview>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetAccountQuery(Guid AccountId) : IQuery<Result<AccountView>>;

public sealed class AccountQueryHandlers(IAppDbContext db, CurrentMembership membership, WorkspaceClock workspaceClock)
    : IQueryHandler<GetAccountsQuery, Result<AccountsOverview>>, IQueryHandler<GetAccountQuery, Result<AccountView>>
{
    public async Task<Result<AccountsOverview>> Handle(GetAccountsQuery query, CancellationToken cancellationToken)
    {
        var accounts = await db.Set<Account>().AsNoTracking()
            .Where(a => query.IncludeArchived || a.Status == AccountStatus.Active)
            .OrderBy(a => a.Status).ThenBy(a => a.SortOrder).ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var endOfMonth = AccountBalances.EndOfMonth(today);
        var movements = await AccountBalances.ComputeAsync(db, today, endOfMonth, cancellationToken);
        var views = accounts.Select(a => ToView(a, AccountBalances.For(a, movements))).ToList();
        var inTotal = views.Where(a => a.Status == AccountStatus.Active && a.IncludeInTotal).ToList();
        var canManage = membership.Role is { } role && RolePermissions.Allows(role, Permission.AccountsManage);
        return new AccountsOverview(
            views,
            inTotal.Sum(a => a.CurrentBalance),
            inTotal.Sum(a => a.ProjectedBalance),
            endOfMonth,
            today,
            canManage);
    }

    public async Task<Result<AccountView>> Handle(GetAccountQuery query, CancellationToken cancellationToken)
    {
        var account = await db.Set<Account>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == query.AccountId, cancellationToken);
        if (account is null)
        {
            return AccountErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var movements = await AccountBalances.ComputeAsync(db, today, AccountBalances.EndOfMonth(today), cancellationToken);
        return ToView(account, AccountBalances.For(account, movements));
    }

    private static AccountView ToView(Account a, AccountBalance balance) => new(
        a.Id,
        a.Name,
        a.Type,
        a.InitialBalance.Amount,
        a.InitialBalanceDate,
        a.IncludeInTotal,
        a.Color,
        a.Icon,
        a.Status,
        balance.Current,
        balance.Projected);
}

// ---------- Cadastro e edição ----------

/// <summary>Campos editáveis de uma conta (FIN-021). <c>IncludeInTotal</c> nulo usa o padrão do tipo (BR-ACC-008).</summary>
public interface IAccountFields
{
    string Name { get; }

    AccountType Type { get; }

    decimal InitialBalance { get; }

    DateOnly? InitialBalanceDate { get; }

    bool? IncludeInTotal { get; }

    string? Color { get; }

    string? Icon { get; }
}

[RequiresPermission(Permission.AccountsManage)]
public sealed record CreateAccountCommand(
    string Name,
    AccountType Type,
    decimal InitialBalance,
    DateOnly? InitialBalanceDate = null,
    bool? IncludeInTotal = null,
    string? Color = null,
    string? Icon = null) : ICommand<Result<Guid>>, IAccountFields;

[RequiresPermission(Permission.AccountsManage)]
public sealed record UpdateAccountCommand(
    Guid AccountId,
    string Name,
    AccountType Type,
    decimal InitialBalance,
    DateOnly? InitialBalanceDate = null,
    bool? IncludeInTotal = null,
    string? Color = null,
    string? Icon = null) : ICommand<Result>, IAccountFields;

internal static class AccountFieldRules
{
    /// <summary>Limite de sanidade de numeric(19,4): evita estouro sem restringir valores reais.</summary>
    public const decimal MaxAbsoluteBalance = 999_999_999_999m;

    public static void Apply<T>(AbstractValidator<T> validator)
        where T : IAccountFields
    {
        validator.RuleFor(x => x.Name).Must(n => Account.NormalizeName(n) is not null)
            .WithMessage($"Informe um nome de 1 a {Account.NameMaxLength} caracteres.");
        validator.RuleFor(x => x.Type).IsInEnum().WithMessage("Escolha o tipo da conta.");
        validator.RuleFor(x => x.InitialBalance).InclusiveBetween(-MaxAbsoluteBalance, MaxAbsoluteBalance)
            .WithMessage("Saldo inicial fora do limite permitido.")
            .Must(v => decimal.Round(v, 2) == v).WithMessage("Use no máximo 2 casas decimais.");
        validator.RuleFor(x => x.Color).Must(c => c is null || Account.IsValidColor(c)).WithMessage("Cor inválida.");
        validator.RuleFor(x => x.Icon).MaximumLength(Account.IconMaxLength);
    }
}

public sealed class CreateAccountValidator : AbstractValidator<CreateAccountCommand>
{
    public CreateAccountValidator() => AccountFieldRules.Apply(this);
}

public sealed class UpdateAccountValidator : AbstractValidator<UpdateAccountCommand>
{
    public UpdateAccountValidator() => AccountFieldRules.Apply(this);
}

[RequiresPermission(Permission.AccountsManage)]
public sealed record ArchiveAccountCommand(Guid AccountId) : ICommand<Result>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record UnarchiveAccountCommand(Guid AccountId) : ICommand<Result>;

/// <summary>BR-ACC-010: exclusão lógica, só sem transações.</summary>
[RequiresPermission(Permission.AccountsManage)]
public sealed record DeleteAccountCommand(Guid AccountId) : ICommand<Result>;

public sealed class AccountCommandHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    IAuditService audit,
    WorkspaceClock workspaceClock,
    TimeProvider clock)
    : ICommandHandler<CreateAccountCommand, Result<Guid>>,
      ICommandHandler<UpdateAccountCommand, Result>,
      ICommandHandler<ArchiveAccountCommand, Result>,
      ICommandHandler<UnarchiveAccountCommand, Result>,
      ICommandHandler<DeleteAccountCommand, Result>
{
    public async Task<Result<Guid>> Handle(CreateAccountCommand command, CancellationToken cancellationToken)
    {
        var fields = await ResolveAsync(command, null, cancellationToken);
        if (fields.IsFailure)
        {
            return fields.Error;
        }

        var (date, includeInTotal, color, icon) = fields.Value;
        var created = Account.Create(tenant.WorkspaceId, command.Name, command.Type, Money.Of(command.InitialBalance), date, includeInTotal, color, icon, clock.GetUtcNow());
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Account>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.AccountCreated, nameof(Account), created.Value.Id), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateAccountCommand command, CancellationToken cancellationToken)
    {
        var account = await FindAsync(command.AccountId, cancellationToken);
        if (account is null)
        {
            return AccountErrors.NotFound;
        }

        var fields = await ResolveAsync(command, account, cancellationToken);
        if (fields.IsFailure)
        {
            return fields.Error;
        }

        var (date, includeInTotal, color, icon) = fields.Value;
        var updated = account.Update(command.Name, command.Type, Money.Of(command.InitialBalance), date, includeInTotal, color, icon);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.AccountUpdated, nameof(Account), account.Id), cancellationToken);
        return Result.Success();
    }

    public Task<Result> Handle(ArchiveAccountCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(command.AccountId, a => a.Archive(), AuditActions.AccountArchived, cancellationToken);

    public Task<Result> Handle(UnarchiveAccountCommand command, CancellationToken cancellationToken) =>
        ChangeAsync(command.AccountId, a => a.Unarchive(), AuditActions.AccountUnarchived, cancellationToken);

    public async Task<Result> Handle(DeleteAccountCommand command, CancellationToken cancellationToken)
    {
        // Lançamentos excluídos não contam: a conta também é só excluída logicamente, e as linhas continuam no banco.
        var hasTransactions = await db.Set<FinancialApp.Domain.Transactions.Transaction>()
            .AnyAsync(t => t.AccountId == command.AccountId, cancellationToken);
        return await ChangeAsync(command.AccountId, a => a.Delete(hasTransactions, clock.GetUtcNow()), AuditActions.AccountDeleted, cancellationToken);
    }

    private async Task<Result> ChangeAsync(Guid accountId, Func<Account, Result> change, string auditAction, CancellationToken cancellationToken)
    {
        var account = await FindAsync(accountId, cancellationToken);
        if (account is null)
        {
            return AccountErrors.NotFound;
        }

        var result = change(account);
        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(auditAction, nameof(Account), account.Id), cancellationToken);
        return Result.Success();
    }

    /// <summary>Regras que dependem do banco ou do "hoje" do workspace: nome único (BR-ACC-002) e data não futura.</summary>
    private async Task<Result<(DateOnly Date, bool IncludeInTotal, string Color, string Icon)>> ResolveAsync(IAccountFields fields, Account? current, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var date = fields.InitialBalanceDate ?? current?.InitialBalanceDate ?? today;
        if (date > today)
        {
            return AccountErrors.InitialBalanceDateInFuture;
        }

        var name = Account.NormalizeName(fields.Name)?.ToLower();
        var duplicate = await db.Set<Account>().AnyAsync(a => a.Name.ToLower() == name && (current == null || a.Id != current.Id), cancellationToken);
        if (duplicate)
        {
            return AccountErrors.DuplicateName;
        }

        return (
            date,
            fields.IncludeInTotal ?? Account.DefaultIncludeInTotal(fields.Type),
            fields.Color ?? current?.Color ?? Account.DefaultColor,
            string.IsNullOrWhiteSpace(fields.Icon) ? current?.Icon ?? Account.DefaultIcon : fields.Icon);
    }

    private Task<Account?> FindAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.Set<Account>().SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken);
}
