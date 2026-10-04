using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Wealth;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Wealth;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Wealth;

public sealed record NetWorthLine(NetWorthGroup Group, string Name, decimal Value);

public sealed record AssetView(Guid Id, string Name, AssetType Type, decimal CurrentValue, DateOnly ValuationDate, string? Notes, WealthItemStatus Status, IReadOnlyList<(DateOnly Date, decimal Value)> Valuations);

public sealed record LiabilityView(Guid Id, string Name, decimal CurrentBalance, DateOnly ReferenceDate, string? Notes, WealthItemStatus Status);

/// <summary>Um ponto da evolução (fechamento mensal ou hoje).</summary>
public sealed record NetWorthPoint(DateOnly Date, decimal Assets, decimal Liabilities, decimal NetWorth, bool IsToday);

/// <summary>FIN-110/111: ativos, passivos, patrimônio líquido, composição e evolução pelos fechamentos mensais.</summary>
public sealed record NetWorthView(
    DateOnly AsOf,
    decimal Assets,
    decimal Liabilities,
    decimal NetWorth,
    IReadOnlyList<NetWorthLine> Lines,
    IReadOnlyList<AssetView> ManualAssets,
    IReadOnlyList<LiabilityView> ManualLiabilities,
    IReadOnlyList<NetWorthPoint> History,
    IReadOnlyList<string> Explanation,
    IReadOnlyList<string> Warnings,
    string EngineVersion,
    bool CanManage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetNetWorthQuery : IQuery<Result<NetWorthView>>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record CreateAssetCommand(string Name, AssetType Type, decimal Value, DateOnly? ValuationDate = null, string? Notes = null) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record UpdateAssetCommand(Guid AssetId, string Name, AssetType Type, string? Notes, WealthItemStatus Status) : ICommand<Result>;

/// <summary>Nova avaliação do bem (BR-NW-005): o histórico guarda as anteriores.</summary>
[RequiresPermission(Permission.AccountsManage)]
public sealed record RevalueAssetCommand(Guid AssetId, decimal Value, DateOnly? ValuationDate = null) : ICommand<Result>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record DeleteAssetCommand(Guid AssetId) : ICommand<Result>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record SaveLiabilityCommand(Guid? LiabilityId, string Name, decimal Balance, DateOnly? ReferenceDate = null, string? Notes = null) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.AccountsManage)]
public sealed record DeleteLiabilityCommand(Guid LiabilityId) : ICommand<Result>;

public sealed class CreateAssetValidator : AbstractValidator<CreateAssetCommand>
{
    public CreateAssetValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome do bem.").MaximumLength(Asset.NameMaxLength);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Value).GreaterThanOrEqualTo(0m).WithMessage("O valor não pode ser negativo.").LessThanOrEqualTo(Asset.MaxAmount);
        RuleFor(x => x.Notes).MaximumLength(Asset.NotesMaxLength);
    }
}

public sealed class UpdateAssetValidator : AbstractValidator<UpdateAssetCommand>
{
    public UpdateAssetValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome do bem.").MaximumLength(Asset.NameMaxLength);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(Asset.NotesMaxLength);
    }
}

public sealed class RevalueAssetValidator : AbstractValidator<RevalueAssetCommand>
{
    public RevalueAssetValidator() => RuleFor(x => x.Value).GreaterThanOrEqualTo(0m).WithMessage("O valor não pode ser negativo.").LessThanOrEqualTo(Asset.MaxAmount);
}

public sealed class SaveLiabilityValidator : AbstractValidator<SaveLiabilityCommand>
{
    public SaveLiabilityValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome.").MaximumLength(Liability.NameMaxLength);
        RuleFor(x => x.Balance).GreaterThanOrEqualTo(0m).WithMessage("O saldo não pode ser negativo.").LessThanOrEqualTo(Asset.MaxAmount);
        RuleFor(x => x.Notes).MaximumLength(Liability.NotesMaxLength);
    }
}

/// <summary>Monta e aplica o <see cref="NetWorthCalculator"/> com os dados atuais (BR-NW-001..003).</summary>
public sealed class NetWorthService(IAppDbContext db, InvoiceLedger ledger)
{
    private static readonly NetWorthCalculator Calculator = new();

    public async Task<FinancialApp.Domain.Engines.EngineResult<NetWorthResult>> CalculateAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var accounts = await db.Set<Account>().AsNoTracking().ToListAsync(cancellationToken);
        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        var assets = await db.Set<Asset>().AsNoTracking().Where(a => a.Status == WealthItemStatus.Active).ToListAsync(cancellationToken);
        var debts = await db.Set<Debt>().AsNoTracking().Where(d => d.Status == DebtStatus.Active).Select(d => new { d.Creditor, Balance = d.CurrentBalance.Amount }).ToListAsync(cancellationToken);
        var cards = await db.Set<CreditCard>().AsNoTracking().Where(c => c.Status == CreditCardStatus.Active).ToListAsync(cancellationToken);
        var usage = await ledger.UsageAsync(cards, cancellationToken);
        var liabilities = await db.Set<Liability>().AsNoTracking().Where(l => l.Status == WealthItemStatus.Active).ToListAsync(cancellationToken);

        return Calculator.Calculate(new NetWorthInput(
            Guid.Empty,
            today,
            Money.DefaultCurrency,
            [.. accounts.Select(a => (a.Name, AccountBalances.For(a, movements).Current))],
            [.. assets.Select(a => new NetWorthItem(GroupOf(a.Type), a.Name, a.CurrentValue))],
            [.. debts.Select(d => (d.Creditor, d.Balance))],
            [.. cards.Select(c => (c.Name, Math.Max(0m, usage[c.Id].Used)))],
            [.. liabilities.Select(l => (l.Name, l.CurrentBalance))]));
    }

    public static NetWorthGroup GroupOf(AssetType type) => type switch
    {
        AssetType.Investment => NetWorthGroup.Investments,
        AssetType.RealEstate => NetWorthGroup.RealEstate,
        AssetType.Vehicle => NetWorthGroup.Vehicles,
        _ => NetWorthGroup.OtherAssets,
    };
}

public sealed class NetWorthHandlers(IAppDbContext db, NetWorthService netWorth, ITenantContext tenant, WorkspaceClock workspaceClock, CurrentMembership membership, IAuditService audit, TimeProvider clock)
    : IQueryHandler<GetNetWorthQuery, Result<NetWorthView>>,
      ICommandHandler<CreateAssetCommand, Result<Guid>>,
      ICommandHandler<UpdateAssetCommand, Result>,
      ICommandHandler<RevalueAssetCommand, Result>,
      ICommandHandler<DeleteAssetCommand, Result>,
      ICommandHandler<SaveLiabilityCommand, Result<Guid>>,
      ICommandHandler<DeleteLiabilityCommand, Result>
{
    public const int HistoryMonths = 24;
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public async Task<Result<NetWorthView>> Handle(GetNetWorthQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var result = await netWorth.CalculateAsync(today, cancellationToken);
        var r = result.Value;
        var assets = await db.Set<Asset>().AsNoTracking().Include(a => a.Valuations).OrderBy(a => a.Name).ToListAsync(cancellationToken);
        var liabilities = await db.Set<Liability>().AsNoTracking().OrderBy(l => l.Name).ToListAsync(cancellationToken);
        var snapshots = await db.Set<FinancialSnapshot>().AsNoTracking()
            .Where(s => s.Kind == SnapshotKind.Monthly && s.NetWorth != null)
            .OrderByDescending(s => s.SnapshotDate).Take(HistoryMonths)
            .Select(s => new { s.SnapshotDate, s.TotalAssets, s.TotalLiabilities, s.NetWorth })
            .ToListAsync(cancellationToken);
        List<NetWorthPoint> history = [.. snapshots.OrderBy(s => s.SnapshotDate).Select(s => new NetWorthPoint(s.SnapshotDate, s.TotalAssets!.Value, s.TotalLiabilities!.Value, s.NetWorth!.Value, false))];
        history.Add(new NetWorthPoint(today, r.Assets, r.Liabilities, r.NetWorth, true));

        return new NetWorthView(
            today,
            r.Assets,
            r.Liabilities,
            r.NetWorth,
            [.. r.Items.OrderBy(i => i.Group).ThenByDescending(i => i.Value).Select(i => new NetWorthLine(i.Group, i.Name, i.Value))],
            [.. assets.Select(a => new AssetView(a.Id, a.Name, a.Type, a.CurrentValue, a.ValuationDate, a.Notes, a.Status, [.. a.Valuations.OrderByDescending(v => v.ValuationDate).Select(v => (v.ValuationDate, v.Value))]))],
            [.. liabilities.Select(l => new LiabilityView(l.Id, l.Name, l.CurrentBalance, l.ReferenceDate, l.Notes, l.Status))],
            history,
            [.. result.Explanation.Steps.Select(s => $"{s.Label}: {s.Amount?.ToString("C2", PtBr)}"), .. result.Assumptions.Select(a => a.Description)],
            [.. result.Warnings.Select(w => w.Message)],
            result.Version.ToString(),
            membership.Role is { } role && RolePermissions.Allows(role, Permission.AccountsManage));
    }

    public async Task<Result<Guid>> Handle(CreateAssetCommand command, CancellationToken cancellationToken)
    {
        var date = await DateAsync(command.ValuationDate, cancellationToken);
        if (date.IsFailure)
        {
            return date.Error;
        }

        var created = Asset.Create(tenant.WorkspaceId, command.Name, command.Type, command.Value, date.Value, command.Notes, clock.GetUtcNow());
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Asset>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("wealth.asset.created", nameof(Asset), created.Value.Id, new Dictionary<string, string> { ["type"] = command.Type.ToString() }), cancellationToken);
        return created.Value.Id;
    }

    public Task<Result> Handle(UpdateAssetCommand command, CancellationToken cancellationToken) =>
        ChangeAssetAsync(command.AssetId, a =>
        {
            var renamed = a.Rename(command.Name, command.Type, command.Notes);
            return renamed.IsFailure ? renamed : a.ChangeStatus(command.Status);
        }, "wealth.asset.updated", cancellationToken);

    public async Task<Result> Handle(RevalueAssetCommand command, CancellationToken cancellationToken)
    {
        var date = await DateAsync(command.ValuationDate, cancellationToken);
        if (date.IsFailure)
        {
            return date.Error;
        }

        var now = clock.GetUtcNow();
        return await ChangeAssetAsync(command.AssetId, a => a.Revalue(command.Value, date.Value, now), "wealth.asset.revalued", cancellationToken);
    }

    public Task<Result> Handle(DeleteAssetCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return ChangeAssetAsync(command.AssetId, a =>
        {
            a.MarkDeleted(now);
            return Result.Success();
        }, "wealth.asset.deleted", cancellationToken);
    }

    public async Task<Result<Guid>> Handle(SaveLiabilityCommand command, CancellationToken cancellationToken)
    {
        var date = await DateAsync(command.ReferenceDate, cancellationToken);
        if (date.IsFailure)
        {
            return date.Error;
        }

        Liability liability;
        if (command.LiabilityId is { } id)
        {
            var existing = await db.Set<Liability>().SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
            if (existing is null)
            {
                return WealthErrors.LiabilityNotFound;
            }

            var updated = existing.Update(command.Name, command.Balance, date.Value, command.Notes);
            if (updated.IsFailure)
            {
                return updated.Error;
            }

            liability = existing;
        }
        else
        {
            var created = Liability.Create(tenant.WorkspaceId, command.Name, command.Balance, date.Value, command.Notes);
            if (created.IsFailure)
            {
                return created.Error;
            }

            liability = created.Value;
            db.Set<Liability>().Add(liability);
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(command.LiabilityId is null ? "wealth.liability.created" : "wealth.liability.updated", nameof(Liability), liability.Id), cancellationToken);
        return liability.Id;
    }

    public async Task<Result> Handle(DeleteLiabilityCommand command, CancellationToken cancellationToken)
    {
        var liability = await db.Set<Liability>().SingleOrDefaultAsync(l => l.Id == command.LiabilityId, cancellationToken);
        if (liability is null)
        {
            return WealthErrors.LiabilityNotFound;
        }

        liability.MarkDeleted(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("wealth.liability.deleted", nameof(Liability), liability.Id), cancellationToken);
        return Result.Success();
    }

    private async Task<Result<DateOnly>> DateAsync(DateOnly? date, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        return date is { } d && d > today ? WealthErrors.FutureDate : date ?? today;
    }

    private async Task<Result> ChangeAssetAsync(Guid assetId, Func<Asset, Result> change, string action, CancellationToken cancellationToken)
    {
        var asset = await db.Set<Asset>().Include(a => a.Valuations).SingleOrDefaultAsync(a => a.Id == assetId, cancellationToken);
        if (asset is null)
        {
            return WealthErrors.AssetNotFound;
        }

        var result = change(asset);
        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(action, nameof(Asset), asset.Id), cancellationToken);
        return Result.Success();
    }
}
