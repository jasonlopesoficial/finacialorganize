using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Dashboard;
using FinancialApp.Application.Recovery;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Health;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Recovery;

/// <summary>T-204 (FIN-063, FIN-114): plano de recuperação, destaque no painel, papéis, isolamento e fechamento.</summary>
public sealed class RecoveryPlanTests(PostgresFixture db) : IAsyncLifetime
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
    public async Task Overdue_bill_starts_at_stabilizing_and_the_dashboard_highlights_it_until_hidden()
    {
        await using (var owner = As(_owner))
        {
            await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            var account = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 2000m, new DateOnly(2026, 11, 1)))).Value;
            await using var read = db.CreateContext(_family.Id);
            var rent = await read.Set<Category>().Where(c => c.SystemKey == "expense.moradia.aluguel").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
            (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, "Aluguel", 1500m, new DateOnly(2026, 11, 5), false, account, rent))).IsSuccess.ShouldBeTrue();
        }

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 10, 15, 0, 0, TimeSpan.Zero));
        await using (var viewer = As(_viewer))
        {
            var plan = (await QueryAsync(viewer, new GetRecoveryPlanQuery())).Value;
            plan.CurrentStep.ShouldBe(RecoveryStep.StabilizeCashFlow);
            plan.RecoveryMode.ShouldBeTrue();
            plan.Steps[0].Actions[0].ShouldContain("1 conta vencida (R$ 1.500,00)");
            plan.CanChangeDisplay.ShouldBeFalse();

            var dashboard = (await QueryAsync(viewer, new GetDashboardQuery())).Value;
            dashboard.Recovery.ShouldNotBeNull();
            dashboard.Recovery.StepNumber.ShouldBe(1);
            dashboard.Recovery.CanHide.ShouldBeFalse();
        }

        await using (var member = As(_member))
        {
            (await member.HandleAsync<SetRecoveryModeHiddenCommand, Result>(new SetRecoveryModeHiddenCommand(true))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<SetRecoveryModeHiddenCommand, Result>(new SetRecoveryModeHiddenCommand(true))).IsSuccess.ShouldBeTrue();
            (await QueryAsync(owner, new GetDashboardQuery())).Value.Recovery.ShouldBeNull("a pessoa escolheu não destacar");
            (await QueryAsync(owner, new GetRecoveryPlanQuery())).Value.RecoveryModeHidden.ShouldBeTrue();
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        await using (var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            var theirs = (await QueryAsync(foreign, new GetRecoveryPlanQuery())).Value;
            theirs.Steps[0].Actions.ShouldNotContain(a => a.Contains("conta vencida"), "a conta vencida da família não aparece aqui");
            theirs.RecoveryMode.ShouldBeFalse("espaço vazio não entra em modo de recuperação");
            theirs.RecoveryModeHidden.ShouldBeFalse();
        }

        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<FinancialHealthSnapshotJob>().RunAsync(TestContext.Current.CancellationToken)).ShouldBe(2);
        }

        await using (var read = db.CreateContext(_family.Id))
        {
            (await read.Set<FinancialSnapshot>().SingleAsync(s => s.Kind == SnapshotKind.Monthly, TestContext.Current.CancellationToken)).RecoveryStep.ShouldBe((short)RecoveryStep.StabilizeCashFlow);
        }

        await using (var owner = As(_owner))
        {
            var history = (await QueryAsync(owner, new GetRecoveryPlanQuery())).Value.History.ShouldHaveSingleItem();
            history.Month.ShouldBe(new DateOnly(2026, 11, 1));
            history.Step.ShouldBe(1);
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
