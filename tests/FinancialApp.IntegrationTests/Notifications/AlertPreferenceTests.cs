using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Notifications;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Notifications;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Notifications;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Notifications;

/// <summary>T-209 (FIN-080, FIN-081): contas vencendo amanhã, fatura fechando, preferências por canal e e-mail único.</summary>
public sealed class AlertPreferenceTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private Workspace _family = null!;
    private Guid _account;
    private Guid _rent;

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
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member));
        await using var owner = As(_owner);
        await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _account = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 10_000m, new DateOnly(2026, 11, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _rent = await read.Set<Category>().Where(c => c.SystemKey == "expense.moradia.aluguel").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin081_bills_due_tomorrow_send_one_email_without_values_in_the_subject()
    {
        await Pending("Aluguel", 1800m, new DateOnly(2026, 11, 4));
        await Pending("Internet", 120m, new DateOnly(2026, 11, 4));
        _factory.Emails.Sent.Clear();

        (await RunJobAsync()).ShouldBe(1, "um aviso para o dono; o membro não recebe vencimentos");
        (await RunJobAsync()).ShouldBe(0, "mesmo dia: não repete");

        var email = _factory.Emails.Sent.ShouldHaveSingleItem();
        email.To.ShouldBe("dono@exemplo.com");
        email.Subject.ShouldBe("Você tem contas vencendo amanhã");
        email.Subject.ShouldNotContain("R$");
        email.TextBody.ShouldContain("Aluguel e Internet");
        CapturingEmailSender.ActionLink(email).ShouldEndWith("/lancamentos");

        await using var owner = As(_owner);
        var center = (await QueryAsync(owner, new GetMyNotificationsQuery())).Value;
        center.Items.ShouldHaveSingleItem().Title.ShouldBe("2 contas vencem amanhã");
    }

    [Fact]
    public async Task Fin080_turning_email_off_keeps_the_in_app_alert_and_in_app_off_keeps_the_email()
    {
        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<SetNotificationPreferenceCommand, Result>(new SetNotificationPreferenceCommand(NotificationCatalog.BillsDue, NotificationChannel.Email, false))).IsSuccess.ShouldBeTrue();
            var prefs = (await QueryAsync(owner, new GetNotificationPreferencesQuery())).Value;
            prefs.Items.Single(p => p.Type == NotificationCatalog.BillsDue).Email.ShouldBeFalse();
            prefs.Items.Single(p => p.Type == NotificationCatalog.BillsDue).InApp.ShouldBeTrue();
        }

        await Pending("Aluguel", 1800m, new DateOnly(2026, 11, 4));
        _factory.Emails.Sent.Clear();
        (await RunJobAsync()).ShouldBe(1);
        _factory.Emails.Sent.ShouldBeEmpty("e-mail de vencimentos desligado");

        await using (var owner = As(_owner))
        {
            (await QueryAsync(owner, new GetMyNotificationsQuery())).Value.Items.ShouldHaveSingleItem();
            (await owner.HandleAsync<SetNotificationPreferenceCommand, Result>(new SetNotificationPreferenceCommand(NotificationCatalog.BillsDue, NotificationChannel.Email, true))).IsSuccess.ShouldBeTrue();
            (await owner.HandleAsync<SetNotificationPreferenceCommand, Result>(new SetNotificationPreferenceCommand(NotificationCatalog.BillsDue, NotificationChannel.InApp, false))).IsSuccess.ShouldBeTrue();
            (await owner.HandleAsync<SetNotificationPreferenceCommand, Result>(new SetNotificationPreferenceCommand("Inexistente", NotificationChannel.Email, true))).Error.Type.ShouldBe(ErrorType.Validation);
        }

        await Pending("Escola", 900m, new DateOnly(2026, 11, 5));
        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero));
        (await RunJobAsync()).ShouldBe(1);
        _factory.Emails.Sent.ShouldHaveSingleItem().Subject.ShouldBe("Você tem contas vencendo amanhã");
        await using (var owner = As(_owner))
        {
            (await QueryAsync(owner, new GetMyNotificationsQuery())).Value.Items.Count.ShouldBe(1, "o aviso de hoje ficou fora da central");
        }
    }

    [Fact]
    public async Task Invoice_closing_in_two_days_is_in_app_only_by_default()
    {
        await using (var owner = As(_owner))
        {
            (await owner.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa", CardBrand.Visa, 5000m, 5, 12))).IsSuccess.ShouldBeTrue();
        }

        _factory.Emails.Sent.Clear();
        (await RunJobAsync()).ShouldBe(1);
        _factory.Emails.Sent.ShouldBeEmpty();
        await using var owner2 = As(_owner);
        (await QueryAsync(owner2, new GetMyNotificationsQuery())).Value.Items.ShouldHaveSingleItem().Title.ShouldBe("Fatura do Visa fecha em 2 dias");
    }

    private async Task Pending(string description, decimal amount, DateOnly date)
    {
        await using var owner = As(_owner);
        (await owner.HandleAsync<CreateTransactionCommand, Result<Guid>>(new CreateTransactionCommand(TransactionType.Expense, description, amount, date, false, _account, _rent))).IsSuccess.ShouldBeTrue();
    }

    private async Task<int> RunJobAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DueAlertJob>().RunAsync(TestContext.Current.CancellationToken);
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
