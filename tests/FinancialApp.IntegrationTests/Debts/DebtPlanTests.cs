using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Debts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Debt;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Debts;

/// <summary>T-200 (FIN-060, FIN-062): plano salvo, desvio planejado × pago, papéis, um plano ativo e isolamento.</summary>
public sealed class DebtPlanTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;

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
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin062_saved_plan_shows_the_500_deviation_and_a_new_estimate()
    {
        Guid bank, family;
        await using (var owner = As(_owner))
        {
            bank = (await owner.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(new DebtFields("Banco X", DebtType.PersonalLoan, 2m, RatePeriod.Monthly, AmortizationSystem.Price, 1000m, null, 15), 10_000m))).Value;
            family = (await owner.HandleAsync<CreateDebtCommand, Result<Guid>>(new CreateDebtCommand(new DebtFields("Tio João", DebtType.Personal, 0m, RatePeriod.Monthly, AmortizationSystem.None, 200m, null, 15), 2000m))).Value;

            var custom = (await QueryAsync(owner, new GetDebtPlanQuery(1700m, CustomOrder: [family]))).Value;
            var mine = custom.Base.Scenarios.Single(s => s.Strategy == DebtStrategyKind.Custom);
            mine.Order[0].ShouldBe("Tio João", "FIN-060: a ordem escolhida vem primeiro");
            custom.CanSave.ShouldBeTrue();
        }

        await using (var member = As(_member))
        {
            (await member.HandleAsync<SaveDebtPlanCommand, Result<Guid>>(new SaveDebtPlanCommand(DebtStrategyKind.Avalanche, 1700m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await QueryAsync(member, new GetDebtPlanQuery(1700m))).Value.CanSave.ShouldBeFalse();
        }

        Guid first;
        await using (var owner = As(_owner))
        {
            first = (await owner.HandleAsync<SaveDebtPlanCommand, Result<Guid>>(new SaveDebtPlanCommand(DebtStrategyKind.Snowball, 1700m))).Value;
            var plan = (await owner.HandleAsync<SaveDebtPlanCommand, Result<Guid>>(new SaveDebtPlanCommand(DebtStrategyKind.Custom, 1700m, [family]))).Value;
            plan.ShouldNotBe(first);

            var saved = (await QueryAsync(owner, new GetDebtPlanTrackingQuery())).Value;
            saved.Strategy.ShouldBe(DebtStrategyKind.Custom);
            saved.StartMonth.ShouldBe(new DateOnly(2026, 11, 1));
            saved.Months.ShouldHaveSingleItem().PlannedPaid.ShouldBe(1700m, "parcelas 1.200 + extra 500 em novembro");
        }

        // Novembro: o plano previa 1.700; foram pagos 1.000 + 200 = 1.200.
        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 15, 15, 0, 0, TimeSpan.Zero));
        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(bank, new DateOnly(2026, 11, 15), 1000m))).IsSuccess.ShouldBeTrue();
            (await owner.HandleAsync<RegisterDebtPaymentCommand, Result<Guid>>(new RegisterDebtPaymentCommand(family, new DateOnly(2026, 11, 15), 200m))).IsSuccess.ShouldBeTrue();
        }

        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 5, 15, 0, 0, TimeSpan.Zero));
        await using (var viewer = As(_viewer))
        {
            var tracking = (await QueryAsync(viewer, new GetDebtPlanTrackingQuery())).Value;
            var november = tracking.Months[0];
            november.ActualPaid.ShouldBe(1200m);
            november.Deviation.ShouldBe(-500m);
            tracking.Months[1].IsCurrent.ShouldBeTrue();
            tracking.Deviation.ShouldBe(-500m, "o mês corrente não entra no desvio");
            tracking.Pace.ShouldBe(DebtPlanPace.Behind);
            tracking.CurrentDebtFreeMonth.ShouldNotBeNull();
            tracking.CurrentDebtFreeMonth!.Value.ShouldBeGreaterThanOrEqualTo(tracking.PlannedDebtFreeMonth!.Value);
            tracking.CanManage.ShouldBeFalse();
        }

        await using (var read = db.CreateContext(_family.Id))
        {
            (await read.Set<DebtPlan>().CountAsync(p => p.IsActive, TestContext.Current.CancellationToken)).ShouldBe(1);
            (await read.Set<DebtPlan>().SingleAsync(p => p.Id == first, TestContext.Current.CancellationToken)).IsActive.ShouldBeFalse();
            (await read.OutboxMessages.CountAsync(m => m.Type == "debts.first-debt-plan-created.v1" && m.WorkspaceId == _family.Id, TestContext.Current.CancellationToken)).ShouldBe(1);
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            (await QueryAsync(foreign, new GetDebtPlanTrackingQuery())).Error.ShouldBe(DebtPlanErrors.NoActivePlan);
            (await foreign.HandleAsync<DeleteDebtPlanCommand, Result>(new DeleteDebtPlanCommand())).Error.ShouldBe(DebtPlanErrors.NoActivePlan);
        }

        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<DeleteDebtPlanCommand, Result>(new DeleteDebtPlanCommand())).IsSuccess.ShouldBeTrue();
            (await QueryAsync(owner, new GetDebtPlanTrackingQuery())).Error.ShouldBe(DebtPlanErrors.NoActivePlan);
        }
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
