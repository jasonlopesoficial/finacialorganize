using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Recurring;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Recurring;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Recurring;

public sealed class RecurringTests(PostgresFixture db) : IAsyncLifetime
{
    // 20/10/2026 em Brasília: horizonte de materialização = 30/11/2026.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 20, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private Guid _itau;
    private Guid _rent;
    private Guid _salary;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_viewer.Id, WorkspaceRole.Viewer));

        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 10_000m, new DateOnly(2026, 1, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        var categories = await read.Set<Category>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        _rent = categories.Single(c => c.SystemKey == "expense.moradia.aluguel").Id;
        _salary = categories.Single(c => c.SystemKey == "income.salario.salario").Id;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin049_rent_on_day_5_materializes_up_to_end_of_next_month_and_projects_the_rest()
    {
        await using var scope = Owner();
        var id = (await Create(scope, "Aluguel", 1800m, new DateOnly(2026, 11, 5))).Value;

        (await OccurrencesAsync(id)).ShouldBe([(new DateOnly(2026, 11, 5), 1800m, TransactionStatus.Pending)]);
        var view = (await QueryAsync(scope, new GetRecurringsQuery())).Value.Items.Single();
        view.NextOccurrences.ShouldBe([new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 5), new DateOnly(2027, 1, 5)]);
        view.Schedule.ShouldBe("Todo mês, dia 5");
    }

    [Fact]
    public async Task Fin049_day_31_uses_last_day_of_short_months()
    {
        await using var scope = Owner();
        var id = (await Create(scope, "Condomínio", 600m, new DateOnly(2026, 10, 31))).Value;

        (await OccurrencesAsync(id)).Select(o => o.Date).ShouldBe([new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 30)]);
    }

    [Fact]
    public async Task Fin050_job_is_idempotent_and_advances_the_window()
    {
        await using (var scope = Owner())
        {
            await Create(scope, "Internet", 120m, new DateOnly(2026, 11, 10));
        }

        await RunJobAsync();
        await RunJobAsync();
        (await AllOccurrencesAsync()).Count(o => o.Date == new DateOnly(2026, 11, 10)).ShouldBe(1);

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 1, 15, 0, 0, TimeSpan.Zero));
        (await RunJobAsync()).ShouldBe(1, "dezembro entra na janela");
        (await RunJobAsync()).ShouldBe(0);
        (await AllOccurrencesAsync()).Select(o => o.Date).ShouldBe([new DateOnly(2026, 11, 10), new DateOnly(2026, 12, 10)]);
    }

    [Fact]
    public async Task Fin051_rent_adjustment_from_december_keeps_the_past()
    {
        Guid oldSeries;
        await using (var scope = Owner())
        {
            oldSeries = (await Create(scope, "Aluguel", 1800m, new DateOnly(2026, 8, 5))).Value;
            foreach (var paid in (await OccurrencesAsync(oldSeries)).Where(o => o.Date < new DateOnly(2026, 11, 1)))
            {
                var tx = await TransactionAt(oldSeries, paid.Date);
                (await scope.HandleAsync<PayTransactionCommand, Result>(new PayTransactionCommand(tx, paid.Date))).IsSuccess.ShouldBeTrue();
            }

            (await scope.HandleAsync<UpdateRecurringFromCommand, Result<Guid>>(new UpdateRecurringFromCommand(oldSeries, new DateOnly(2026, 12, 5), "Aluguel", 1950m, _rent, _itau, null, false))).IsSuccess.ShouldBeTrue();
        }

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 15, 15, 0, 0, TimeSpan.Zero));
        await RunJobAsync();

        var all = await AllOccurrencesAsync();
        all.Single(o => o.Date == new DateOnly(2026, 10, 5)).ShouldBe((new DateOnly(2026, 10, 5), 1800m, TransactionStatus.Paid));
        all.Single(o => o.Date == new DateOnly(2026, 11, 5)).Amount.ShouldBe(1800m);
        all.Single(o => o.Date == new DateOnly(2026, 12, 5)).Amount.ShouldBe(1950m);
        all.Count(o => o.Date == new DateOnly(2026, 12, 5)).ShouldBe(1, "a série antiga termina em 04/12");

        await using var read = Owner();
        var views = (await QueryAsync(read, new GetRecurringsQuery(IncludeEnded: true))).Value.Items;
        views.Single(v => v.Id == oldSeries).EndDate.ShouldBe(new DateOnly(2026, 12, 4));
        views.Single(v => v.Id != oldSeries).NextOccurrences[0].ShouldBe(new DateOnly(2026, 12, 5));
    }

    [Fact]
    public async Task Splitting_at_the_first_occurrence_replaces_the_whole_series()
    {
        await using var scope = Owner();
        var old = (await Create(scope, "Aluguel", 1800m, new DateOnly(2026, 11, 5))).Value;

        var renewed = (await scope.HandleAsync<UpdateRecurringFromCommand, Result<Guid>>(new UpdateRecurringFromCommand(old, new DateOnly(2026, 11, 5), "Aluguel", 1950m, _rent, _itau, null, false))).Value;

        var views = (await QueryAsync(scope, new GetRecurringsQuery(IncludeEnded: true))).Value.Items;
        views.Single(v => v.Id == old).Status.ShouldBe(RecurringStatus.Ended);
        views.Single(v => v.Id == renewed).NextOccurrences[0].ShouldBe(new DateOnly(2026, 11, 5));
        (await AllOccurrencesAsync()).ShouldBe([(new DateOnly(2026, 11, 5), 1950m, TransactionStatus.Pending)]);
    }

    [Fact]
    public async Task Only_this_edit_survives_an_edit_of_all()
    {
        await using var scope = Owner();
        var id = (await Create(scope, "Energia", 200m, new DateOnly(2026, 10, 25), estimated: true)).Value;
        var november = await TransactionAt(id, new DateOnly(2026, 11, 25));
        (await scope.HandleAsync<UpdateTransactionCommand, Result>(new UpdateTransactionCommand(november, "Energia", 235.40m, new DateOnly(2026, 11, 25), _itau, _rent))).IsSuccess.ShouldBeTrue();

        (await scope.HandleAsync<UpdateRecurringCommand, Result>(new UpdateRecurringCommand(id, Fields("Energia", 210m, new DateOnly(2026, 10, 25))))).IsSuccess.ShouldBeTrue();

        var all = await AllOccurrencesAsync();
        all.Single(o => o.Date == new DateOnly(2026, 10, 25)).Amount.ShouldBe(210m);
        all.Single(o => o.Date == new DateOnly(2026, 11, 25)).Amount.ShouldBe(235.40m, "exceção (BR-REC-006) não é sobrescrita");
        all.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Fin052_ending_cancels_future_pending_and_stops_projection()
    {
        await using var scope = Owner();
        var id = (await Create(scope, "Academia", 99.90m, new DateOnly(2026, 10, 25))).Value;

        (await scope.HandleAsync<EndRecurringCommand, Result>(new EndRecurringCommand(id, new DateOnly(2026, 11, 1)))).IsSuccess.ShouldBeTrue();

        var all = await AllOccurrencesAsync();
        all.Single(o => o.Date == new DateOnly(2026, 10, 25)).Status.ShouldBe(TransactionStatus.Pending);
        all.Single(o => o.Date == new DateOnly(2026, 11, 25)).Status.ShouldBe(TransactionStatus.Canceled);
        (await QueryAsync(scope, new GetRecurringsQuery())).Value.Items.Single().NextOccurrences.ShouldBe([new DateOnly(2026, 10, 25)], "nada depois do encerramento");

        _clock.SetUtcNow(new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero));
        (await RunJobAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Pause_resume_skip_and_delete()
    {
        await using var scope = Owner();
        var id = (await Create(scope, "Salário", 5000m, new DateOnly(2026, 11, 5), TransactionType.Income, _salary)).Value;

        (await scope.HandleAsync<PauseRecurringCommand, Result>(new PauseRecurringCommand(id))).IsSuccess.ShouldBeTrue();
        (await OccurrencesAsync(id)).ShouldBeEmpty();
        (await RunJobAsync()).ShouldBe(0, "pausada não materializa");

        (await scope.HandleAsync<ResumeRecurringCommand, Result>(new ResumeRecurringCommand(id))).IsSuccess.ShouldBeTrue();
        (await OccurrencesAsync(id)).Select(o => o.Date).ShouldBe([new DateOnly(2026, 11, 5)]);

        (await scope.HandleAsync<SkipOccurrenceCommand, Result>(new SkipOccurrenceCommand(id, new DateOnly(2026, 11, 5)))).IsSuccess.ShouldBeTrue();
        (await scope.HandleAsync<SkipOccurrenceCommand, Result>(new SkipOccurrenceCommand(id, new DateOnly(2026, 12, 5)))).IsSuccess.ShouldBeTrue("futura virtual também pode ser pulada");
        (await scope.HandleAsync<SkipOccurrenceCommand, Result>(new SkipOccurrenceCommand(id, new DateOnly(2026, 12, 6)))).Error.Code.ShouldBe("Recurring.InvalidRule");

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 20, 15, 0, 0, TimeSpan.Zero));
        await RunJobAsync();
        (await OccurrencesAsync(id)).Where(o => o.Date == new DateOnly(2026, 12, 5)).ShouldHaveSingleItem().Status.ShouldBe(TransactionStatus.Canceled);

        (await scope.HandleAsync<DeleteRecurringCommand, Result>(new DeleteRecurringCommand(id))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetRecurringsQuery())).Value.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Card_subscription_materializes_only_up_to_today_on_the_card_invoice()
    {
        await using var scope = Owner();
        var card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa", CardBrand.Visa, 2000m, 3, 10))).Value;
        Guid streaming;
        await using (var read = db.CreateContext(_family.Id))
        {
            streaming = await read.Set<Category>().Where(c => c.SystemKey == "expense.assinaturas.streaming_de_video").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        var id = (await scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(new RecurringFields(
            TransactionType.Expense, "Streaming", 39.90m, false, streaming, null, card, RecurrenceFrequency.Monthly, 1, new DateOnly(2026, 10, 15))))).Value;

        (await OccurrencesAsync(id)).Select(o => o.Date).ShouldBe([new DateOnly(2026, 10, 15)]);
        (await QueryAsync(scope, new GetCreditCardsQuery())).Value.Cards.Single().Used.ShouldBe(39.90m);

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 16, 15, 0, 0, TimeSpan.Zero));
        await RunJobAsync();
        (await OccurrencesAsync(id)).Select(o => o.Date).ShouldBe([new DateOnly(2026, 10, 15), new DateOnly(2026, 11, 15)]);
    }

    [Fact]
    public async Task Viewer_cannot_manage_and_other_workspace_is_out_of_reach()
    {
        await using (var viewer = ActingAs.Scope(_factory, _viewer.Id, _family.Id))
        {
            (await Create(viewer, "Leitor", 10m, new DateOnly(2026, 11, 1))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        Guid foreign;
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
            var account = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Secreta", AccountType.Checking, 0m))).Value;
            await using var read = db.CreateContext(other.Id);
            var category = await read.Set<Category>().Where(c => c.SystemKey == "expense.moradia.aluguel").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
            foreign = (await scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(new RecurringFields(TransactionType.Expense, "Segredo", 1m, false, category, account, null, RecurrenceFrequency.Monthly, 1, new DateOnly(2026, 11, 1))))).Value;
        }

        await using var mine = Owner();
        (await mine.HandleAsync<PauseRecurringCommand, Result>(new PauseRecurringCommand(foreign))).Error.ShouldBe(RecurringErrors.NotFound);
        (await QueryAsync(mine, new GetRecurringsQuery(true))).Value.Items.ShouldBeEmpty();
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private RecurringFields Fields(string description, decimal amount, DateOnly start, TransactionType type = TransactionType.Expense, Guid? category = null, bool estimated = false) =>
        new(type, description, amount, estimated, category ?? _rent, _itau, null, RecurrenceFrequency.Monthly, 1, start);

    private Task<Result<Guid>> Create(AsyncServiceScope scope, string description, decimal amount, DateOnly start, TransactionType type = TransactionType.Expense, Guid? category = null, bool estimated = false) =>
        scope.HandleAsync<CreateRecurringCommand, Result<Guid>>(new CreateRecurringCommand(Fields(description, amount, start, type, category, estimated)));

    private async Task<int> RunJobAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<RecurringMaterializationJob>().RunAsync(TestContext.Current.CancellationToken);
    }

    private async Task<List<(DateOnly Date, decimal Amount, TransactionStatus Status)>> OccurrencesAsync(Guid recurringId)
    {
        await using var read = db.CreateContext(_family.Id);
        var rows = await read.Set<Transaction>().AsNoTracking().Where(t => t.RecurringTransactionId == recurringId).OrderBy(t => t.OccurrenceDate).ToListAsync(TestContext.Current.CancellationToken);
        return [.. rows.Select(t => (t.OccurrenceDate!.Value, t.Amount.Amount, t.Status))];
    }

    private async Task<List<(DateOnly Date, decimal Amount, TransactionStatus Status)>> AllOccurrencesAsync()
    {
        await using var read = db.CreateContext(_family.Id);
        var rows = await read.Set<Transaction>().AsNoTracking().Where(t => t.RecurringTransactionId != null).OrderBy(t => t.OccurrenceDate).ToListAsync(TestContext.Current.CancellationToken);
        return [.. rows.Select(t => (t.OccurrenceDate!.Value, t.Amount.Amount, t.Status))];
    }

    private async Task<Guid> TransactionAt(Guid recurringId, DateOnly date)
    {
        await using var read = db.CreateContext(_family.Id);
        return await read.Set<Transaction>().Where(t => t.RecurringTransactionId == recurringId && t.OccurrenceDate == date).Select(t => t.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}
