using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Debts;
using FinancialApp.Application.Goals;
using FinancialApp.Application.Health;
using FinancialApp.Application.Transactions;
using FinancialApp.Application.Wealth;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Wealth;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Wealth;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Health;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Wealth;

/// <summary>T-203 (FIN-109..111): reserva de emergência, patrimônio líquido, fechamento mensal, papéis e isolamento.</summary>
public sealed class WealthTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private Dictionary<string, Guid> _categories = null!;
    private Guid _itau;
    private Guid _savings;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member), (_viewer.Id, WorkspaceRole.Viewer));
        await using var scope = As(_owner);
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 20_000m, new DateOnly(2026, 11, 1)))).Value;
        _savings = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Poupança", AccountType.Savings, 4500m, new DateOnly(2026, 11, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _categories = await read.Set<Category>().Where(c => c.SystemKey != null).ToDictionaryAsync(c => c.SystemKey!, c => c.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin109_to_Fin111_reserve_net_worth_and_monthly_evolution()
    {
        foreach (var (year, month) in new[] { (2026, 11), (2026, 12), (2027, 1) })
        {
            await Paid("Aluguel", 3000m, new DateOnly(year, month, 10));
        }

        _clock.SetUtcNow(new DateTimeOffset(2027, 2, 10, 15, 0, 0, TimeSpan.Zero));

        // FIN-109: 3 meses de 3.000 essenciais, 4.500 na poupança marcada, 6 meses → alvo 18.000 e 25%.
        await using (var member = As(_member))
        {
            (await member.HandleAsync<ConfigureEmergencyFundCommand, Result<Guid>>(new ConfigureEmergencyFundCommand(6, null, [_savings]))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var owner = As(_owner))
        {
            var goalId = (await owner.HandleAsync<ConfigureEmergencyFundCommand, Result<Guid>>(new ConfigureEmergencyFundCommand(6, null, [_savings]))).Value;
            var reserve = (await QueryAsync(owner, new GetEmergencyFundQuery())).Value;
            reserve.EssentialMonthly.ShouldBe(3000m);
            reserve.Source.ShouldBe(EssentialMonthlySource.History);
            reserve.Target.ShouldBe(18_000m);
            reserve.Accumulated.ShouldBe(4500m);
            reserve.Progress.ShouldBe(0.25m);
            reserve.Configured.ShouldBeTrue();
            reserve.Accounts.Single(a => a.Id == _savings).IsReserve.ShouldBeTrue();

            var goal = (await QueryAsync(owner, new GetGoalQuery(goalId))).Value.Goal;
            goal.Type.ShouldBe(GoalType.EmergencyFund);
            goal.TargetAmount.ShouldBe(18_000m);
            goal.CurrentAmount.ShouldBe(4500m, "a meta de reserva soma as contas marcadas");

            (await owner.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(goalId, new DateOnly(2027, 2, 10), 500m))).IsSuccess.ShouldBeTrue();
            (await QueryAsync(owner, new GetEmergencyFundQuery())).Value.Accumulated.ShouldBe(5000m, "contas + aportes na meta");
            (await QueryAsync(owner, new GetFinancialHealthQuery())).Value.Indicators.Single(i => i.Code == HealthIndicatorCode.EmergencyFundCoverage).Inputs["reserve"].ShouldBe(5000m);

            // FIN-110: contas 11.000 + 4.500, carro 40.000; dívida 15.000 e passivo 500.
            (await owner.HandleAsync<CreateAssetCommand, Result<Guid>>(new CreateAssetCommand("Carro", AssetType.Vehicle, 40_000m))).IsSuccess.ShouldBeTrue();
            (await owner.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(new DebtFields("Banco X", DebtType.PersonalLoan, 2m, RatePeriod.Monthly, AmortizationSystem.Price, 800m, null, 15), 15_000m))).IsSuccess.ShouldBeTrue();
            (await owner.HandleAsync<SaveLiabilityCommand, Result<Guid>>(new SaveLiabilityCommand(null, "Tio João", 500m))).IsSuccess.ShouldBeTrue();

            var wealth = (await QueryAsync(owner, new GetNetWorthQuery())).Value;
            wealth.Assets.ShouldBe(55_500m);
            wealth.Liabilities.ShouldBe(15_500m);
            wealth.NetWorth.ShouldBe(40_000m);
            wealth.History.ShouldHaveSingleItem().IsToday.ShouldBeTrue();
        }

        await using (var member = As(_member))
        {
            (await member.HandleAsync<CreateAssetCommand, Result<Guid>>(new CreateAssetCommand("Moto", AssetType.Vehicle, 1m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var viewer = As(_viewer))
        {
            var seen = (await QueryAsync(viewer, new GetNetWorthQuery())).Value;
            seen.NetWorth.ShouldBe(40_000m);
            seen.CanManage.ShouldBeFalse();
        }

        // FIN-111 + BR-RES-006: fechamento de janeiro grava o patrimônio; em março o alvo da reserva acompanha a média.
        (await RunJobAsync()).ShouldBe(1);
        await Paid("Aluguel", 6000m, new DateOnly(2027, 2, 15));
        _clock.SetUtcNow(new DateTimeOffset(2027, 3, 2, 15, 0, 0, TimeSpan.Zero));
        (await RunJobAsync()).ShouldBe(1);

        await using (var owner = As(_owner))
        {
            var wealth = (await QueryAsync(owner, new GetNetWorthQuery())).Value;
            wealth.History.Count.ShouldBe(3, "janeiro, fevereiro e hoje");
            wealth.History[0].Date.ShouldBe(new DateOnly(2027, 1, 31));
            wealth.History[0].NetWorth.ShouldBe(40_000m);
            (await QueryAsync(owner, new GetEmergencyFundQuery())).Value.Target.ShouldBe(22_500m, "(3 × 3.000 + 6.000) / 4 = 3.750 × 6");
        }

        await using (var read = db.CreateContext(_family.Id))
        {
            (await read.Set<Goal>().SingleAsync(g => g.Type == GoalType.EmergencyFund, TestContext.Current.CancellationToken)).TargetAmount.ShouldBe(22_500m);
            (await read.Set<FinancialSnapshot>().CountAsync(s => s.Kind == SnapshotKind.Monthly && s.NetWorth != null, TestContext.Current.CancellationToken)).ShouldBe(2);
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        Guid carId;
        await using (var read = db.CreateContext(_family.Id))
        {
            carId = await read.Set<Asset>().Select(a => a.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            var theirs = (await QueryAsync(foreign, new GetNetWorthQuery())).Value;
            theirs.NetWorth.ShouldBe(0m);
            theirs.ManualAssets.ShouldBeEmpty();
            (await QueryAsync(foreign, new GetEmergencyFundQuery())).Value.Accumulated.ShouldBe(0m);
            (await foreign.HandleAsync<DeleteAssetCommand, Result>(new DeleteAssetCommand(carId))).Error.ShouldBe(WealthErrors.AssetNotFound);
            (await foreign.HandleAsync<ConfigureEmergencyFundCommand, Result<Guid>>(new ConfigureEmergencyFundCommand(6, 1000m, [_savings]))).Error.ShouldBe(TransactionErrors.AccountNotFound);
        }
    }

    private async Task Paid(string description, decimal amount, DateOnly date)
    {
        _clock.SetUtcNow(new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero));
        await using var scope = As(_owner);
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, description, amount, date, true, _itau, _categories["expense.moradia.aluguel"]))).IsSuccess.ShouldBeTrue();
    }

    private async Task<int> RunJobAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FinancialHealthSnapshotJob>().RunAsync(TestContext.Current.CancellationToken);
    }

    private AsyncServiceScope As(ApplicationUser user) => ActingAs.Scope(_factory, user.Id, _family.Id);

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}
