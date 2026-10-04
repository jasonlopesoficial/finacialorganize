using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Goals;
using FinancialApp.Application.Health;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Goals;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Goals;

/// <summary>T-202 (FIN-068, FIN-069): metas, aportes, papéis, isolamento e a reserva na saúde financeira.</summary>
public sealed class GoalTests(PostgresFixture db) : IAsyncLifetime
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
    public async Task Fin068_and_Fin069_travel_goal_with_contributions_roles_and_completion()
    {
        Guid travel;
        await using (var owner = As(_owner))
        {
            travel = (await owner.HandleAsync<CreateGoalCommand, Result<Guid>>(new CreateGoalCommand(Travel()))).Value;
            var view = (await QueryAsync(owner, new GetGoalsQuery())).Value.Active.ShouldHaveSingleItem();
            view.RequiredMonthly.ShouldBe(400m);
            view.CurrentAmount.ShouldBe(1200m);
            view.Pace.ShouldBe(GoalPace.NoPlan);
        }

        await using (var member = As(_member))
        {
            (await member.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(travel, new DateOnly(2026, 11, 1), 400m))).IsSuccess.ShouldBeTrue("membro pode guardar");
            (await member.HandleAsync<CreateGoalCommand, Result<Guid>>(new CreateGoalCommand(Travel()))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            var overview = (await QueryAsync(member, new GetGoalsQuery())).Value;
            overview.CanManage.ShouldBeFalse();
            overview.CanContribute.ShouldBeTrue();
            overview.TotalSaved.ShouldBe(1600m);
        }

        await using (var viewer = As(_viewer))
        {
            (await viewer.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(travel, new DateOnly(2026, 11, 1), 1m))).Error.Code.ShouldBe("Workspace.PermissionDenied");
            (await QueryAsync(viewer, new GetGoalQuery(travel))).Value.Contributions.ShouldHaveSingleItem();
        }

        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(travel, new DateOnly(2026, 11, 2), 1m))).Error.ShouldBe(GoalErrors.FutureDate);
            (await owner.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(travel, new DateOnly(2026, 11, 1), 4400m))).IsSuccess.ShouldBeTrue();
            var detail = (await QueryAsync(owner, new GetGoalQuery(travel))).Value;
            detail.Goal.Status.ShouldBe(GoalStatus.Achieved);
            detail.Goal.Progress.ShouldBe(1m);
        }

        await using (var read = db.CreateContext(_family.Id))
        {
            (await read.OutboxMessages.CountAsync(m => m.Type == "goals.goal-completed.v1" && m.WorkspaceId == _family.Id, TestContext.Current.CancellationToken)).ShouldBe(1);
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            (await QueryAsync(foreign, new GetGoalsQuery())).Value.Active.ShouldBeEmpty();
            (await QueryAsync(foreign, new GetGoalQuery(travel))).Error.ShouldBe(GoalErrors.NotFound);
            (await foreign.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(travel, new DateOnly(2026, 11, 1), 1m))).Error.ShouldBe(GoalErrors.NotFound);
            (await foreign.HandleAsync<DeleteGoalCommand, Result>(new DeleteGoalCommand(travel))).Error.ShouldBe(GoalErrors.NotFound);
        }
    }

    [Fact]
    public async Task Emergency_fund_follows_the_linked_account_is_unique_and_feeds_financial_health()
    {
        await using var owner = As(_owner);
        var savings = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Poupança", AccountType.Savings, 3000m, new DateOnly(2026, 11, 1)))).Value;
        var fields = new GoalFields("Reserva", GoalType.EmergencyFund, 18_000m, null, 0m, 500m, savings, null);

        var reserve = (await owner.HandleAsync<CreateGoalCommand, Result<Guid>>(new CreateGoalCommand(fields))).Value;
        (await owner.HandleAsync<CreateGoalCommand, Result<Guid>>(new CreateGoalCommand(fields with { LinkedAccountId = null }))).Error.ShouldBe(GoalErrors.EmergencyFundExists);
        (await owner.HandleAsync<AddGoalContributionCommand, Result<Guid>>(new AddGoalContributionCommand(reserve, new DateOnly(2026, 11, 1), 10m))).Error.ShouldBe(GoalErrors.LinkedToAccount);

        var view = (await QueryAsync(owner, new GetGoalQuery(reserve))).Value.Goal;
        view.CurrentAmount.ShouldBe(3000m, "saldo da conta vinculada");
        view.LinkedAccountName.ShouldBe("Poupança");
        view.ForecastMonth.ShouldBe(new DateOnly(2029, 5, 1), "15.000 / 500 = 30 meses depois de novembro/2026");

        var health = (await QueryAsync(owner, new GetFinancialHealthQuery())).Value;
        health.Indicators.Single(i => i.Code == HealthIndicatorCode.EmergencyFundCoverage).Inputs["reserve"].ShouldBe(3000m);

        (await owner.HandleAsync<ChangeGoalStatusCommand, Result>(new ChangeGoalStatusCommand(reserve, GoalStatus.Canceled))).IsSuccess.ShouldBeTrue();
        (await owner.HandleAsync<CreateGoalCommand, Result<Guid>>(new CreateGoalCommand(fields with { LinkedAccountId = null, InitialAmount = 100m }))).IsSuccess.ShouldBeTrue("a cancelada não bloqueia uma nova");
        (await owner.HandleAsync<ChangeGoalStatusCommand, Result>(new ChangeGoalStatusCommand(reserve, GoalStatus.Active))).Error.ShouldBe(GoalErrors.EmergencyFundExists);
    }

    private static GoalFields Travel() => new("Viagem", GoalType.Travel, 6000m, new DateOnly(2027, 11, 1), 1200m, null, null, null);

    private AsyncServiceScope As(ApplicationUser user) => ActingAs.Scope(_factory, user.Id, _family.Id);

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}
