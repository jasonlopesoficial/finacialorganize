using System.Net;
using System.Net.Http.Json;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.CreditCards;

public sealed class CreditCardTests(PostgresFixture db) : IAsyncLifetime
{
    // 20/10/2026 12:00 em Brasília.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 10, 20, 15, 0, 0, TimeSpan.Zero));
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _family = null!;
    private Guid _itau;
    private Guid _card;
    private Guid _groceries;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s =>
        {
            ActingAs.Enable(s);
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock));
        });
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família");

        await using var scope = Owner();
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _itau = (await scope.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 5000m, new DateOnly(2026, 10, 1)))).Value;
        _card = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Visa Itaú", CardBrand.Visa, 8000m, 3, 10, _itau))).Value;
        await using var read = db.CreateContext(_family.Id);
        _groceries = await read.Set<Category>().Where(c => c.SystemKey == "expense.alimentacao.supermercado").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Fin037_new_card_has_full_limit_and_empty_current_invoice()
    {
        await using var scope = Owner();
        var card = (await QueryAsync(scope, new GetCreditCardsQuery())).Value.Cards.Single();

        card.Available.ShouldBe(8000m);
        card.UsagePercent.ShouldBe(0);
        card.CurrentInvoice.Total.ShouldBe(0m);
        card.CurrentInvoice.DueDate.ShouldBe(new DateOnly(2026, 11, 10), "hoje 20/10: fatura que fecha 03/11");
    }

    [Fact]
    public async Task Fin038_purchase_before_and_after_closing()
    {
        await using var scope = Owner();
        await Purchase(scope, "Antes", 200m, new DateOnly(2026, 10, 2));
        await Purchase(scope, "Depois", 200m, new DateOnly(2026, 10, 4));

        var invoices = (await QueryAsync(scope, new GetCardInvoicesQuery(_card))).Value.Invoices;
        invoices.Single(i => i.DueDate == new DateOnly(2026, 10, 10)).Purchases.ShouldBe(200m);
        invoices.Single(i => i.DueDate == new DateOnly(2026, 11, 10)).Purchases.ShouldBe(200m);
    }

    [Fact]
    public async Task Fin039_notebook_in_10_creates_parcels_on_future_invoices_and_uses_limit()
    {
        await using var scope = Owner();
        (await Purchase(scope, "Notebook", 6000m, new DateOnly(2026, 10, 15), 10)).IsSuccess.ShouldBeTrue();

        var invoices = (await QueryAsync(scope, new GetCardInvoicesQuery(_card))).Value.Invoices.Where(i => i.Purchases > 0).ToList();
        invoices.Count.ShouldBe(10);
        invoices.ShouldAllBe(i => i.Purchases == 600m);
        invoices[0].DueDate.ShouldBe(new DateOnly(2026, 11, 10));
        invoices[^1].DueDate.ShouldBe(new DateOnly(2027, 8, 10));

        var card = (await QueryAsync(scope, new GetCreditCardsQuery())).Value.Cards.Single();
        card.Used.ShouldBe(6000m);
        card.Available.ShouldBe(2000m);
        card.UsagePercent.ShouldBe(75);

        // Competência = mês da fatura: outubro sem parcela, novembro com a 1/10.
        (await QueryAsync(scope, new GetTransactionsQuery(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)))).Value.Total.ShouldBe(0);
        var november = (await QueryAsync(scope, new GetTransactionsQuery(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)))).Value.Items.Single();
        november.InstallmentNumber.ShouldBe(1);
        november.InstallmentCount.ShouldBe(10);
        november.CreditCardName.ShouldBe("Visa Itaú");
        november.Date.ShouldBe(new DateOnly(2026, 10, 15), "data de todas as parcelas = data da compra");

        var account = (await QueryAsync(scope, new GetAccountsQuery())).Value.Accounts.Single();
        account.CurrentBalance.ShouldBe(5000m, "compra no cartão não mexe na conta");
    }

    [Fact]
    public async Task Cents_go_to_the_first_installment()
    {
        await using var scope = Owner();
        await Purchase(scope, "Tênis", 100m, new DateOnly(2026, 10, 15), 3);

        var parcels = (await QueryAsync(scope, new GetTransactionsQuery(CreditCardId: _card))).Value.Items.OrderBy(i => i.InstallmentNumber).Select(i => i.Amount);
        parcels.ShouldBe([33.34m, 33.33m, 33.33m]);
    }

    [Fact]
    public async Task Fin041_full_payment_moves_cash_without_double_counting()
    {
        await using var scope = Owner();
        await Purchase(scope, "Mercado", 700m, new DateOnly(2026, 10, 5));
        await Purchase(scope, "Farmácia", 500m, new DateOnly(2026, 10, 10));

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 5, 15, 0, 0, TimeSpan.Zero));
        (await scope.HandleAsync<PayInvoiceCommand, Result<Guid>>(new PayInvoiceCommand(_card, new DateOnly(2026, 11, 1), _itau, 1200m))).IsSuccess.ShouldBeTrue();

        var invoice = (await QueryAsync(scope, new GetCardInvoicesQuery(_card))).Value.Invoices.Single(i => i.ReferenceMonth == new DateOnly(2026, 11, 1));
        invoice.Total.ShouldBe(1200m);
        invoice.Remaining.ShouldBe(0m);
        invoice.Status.ShouldBe(InvoiceStatus.Paid);

        (await QueryAsync(scope, new GetAccountsQuery())).Value.Accounts.Single().CurrentBalance.ShouldBe(3800m);
        (await QueryAsync(scope, new GetTransactionsQuery(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)))).Value.Totals.Expense.ShouldBe(1200m, "despesas de outubro não mudam");
        (await QueryAsync(scope, new GetTransactionsQuery(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)))).Value.Totals.Expense.ShouldBe(0m, "pagamento de fatura não é despesa");
        (await QueryAsync(scope, new GetCreditCardsQuery())).Value.Cards.Single().Available.ShouldBe(8000m);
    }

    [Fact]
    public async Task Fin041_partial_payment_leaves_balance_that_carries_after_due_date()
    {
        await using var scope = Owner();
        await Purchase(scope, "Mercado", 1200m, new DateOnly(2026, 10, 5));

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 5, 15, 0, 0, TimeSpan.Zero));
        await scope.HandleAsync<PayInvoiceCommand, Result<Guid>>(new PayInvoiceCommand(_card, new DateOnly(2026, 11, 1), _itau, 500m));
        var november = (await QueryAsync(scope, new GetCardInvoicesQuery(_card))).Value.Invoices.Single(i => i.ReferenceMonth == new DateOnly(2026, 11, 1));
        november.Status.ShouldBe(InvoiceStatus.PartiallyPaid);
        november.Remaining.ShouldBe(700m);
        november.IsOverdue.ShouldBeFalse();

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 15, 15, 0, 0, TimeSpan.Zero));
        var invoices = (await QueryAsync(scope, new GetCardInvoicesQuery(_card))).Value.Invoices;
        invoices.Single(i => i.ReferenceMonth == new DateOnly(2026, 11, 1)).IsOverdue.ShouldBeTrue();
        var december = invoices.Single(i => i.ReferenceMonth == new DateOnly(2026, 12, 1));
        december.CarriedOver.ShouldBe(700m, "BR-BILL-011: saldo não pago é transportado");
        december.Total.ShouldBe(700m);
    }

    [Fact]
    public async Task Fin042_available_limit_after_paying_first_installment()
    {
        await using var scope = Owner();
        await Purchase(scope, "Notebook", 6000m, new DateOnly(2026, 10, 15), 10);

        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 5, 15, 0, 0, TimeSpan.Zero));
        await scope.HandleAsync<PayInvoiceCommand, Result<Guid>>(new PayInvoiceCommand(_card, new DateOnly(2026, 11, 1), _itau, 600m));

        (await QueryAsync(scope, new GetCreditCardsQuery())).Value.Cards.Single().Available.ShouldBe(2600m);
    }

    [Fact]
    public async Task Deleting_one_parcel_removes_the_whole_purchase_and_frees_limit()
    {
        await using var scope = Owner();
        await Purchase(scope, "Geladeira", 3000m, new DateOnly(2026, 10, 15), 6);
        var parcel = (await QueryAsync(scope, new GetTransactionsQuery(CreditCardId: _card))).Value.Items.First();

        (await scope.HandleAsync<PayTransactionCommand, Result>(new PayTransactionCommand(parcel.Id))).Error.ShouldBe(TransactionErrors.CardHasNoPaymentStatus);
        (await scope.HandleAsync<UpdateCardPurchaseCommand, Result>(new UpdateCardPurchaseCommand(parcel.Id, "Geladeira", 1m, parcel.Date, _groceries))).Error.ShouldBe(TransactionErrors.InstallmentFixed);
        (await scope.HandleAsync<UpdateCardPurchaseCommand, Result>(new UpdateCardPurchaseCommand(parcel.Id, "Geladeira nova", parcel.Amount, parcel.Date, _groceries))).IsSuccess.ShouldBeTrue("descrição pode mudar");

        (await scope.HandleAsync<DeleteTransactionCommand, Result>(new DeleteTransactionCommand(parcel.Id))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetTransactionsQuery(CreditCardId: _card))).Value.Total.ShouldBe(0);
        (await QueryAsync(scope, new GetCreditCardsQuery())).Value.Cards.Single().Available.ShouldBe(8000m);
    }

    [Fact]
    public async Task Changing_date_of_single_purchase_moves_it_to_another_invoice()
    {
        await using var scope = Owner();
        var id = (await Purchase(scope, "Sapato", 150m, new DateOnly(2026, 10, 2))).Value;

        (await scope.HandleAsync<UpdateCardPurchaseCommand, Result>(new UpdateCardPurchaseCommand(id, "Sapato", 150m, new DateOnly(2026, 10, 5), _groceries))).IsSuccess.ShouldBeTrue();

        var invoices = (await QueryAsync(scope, new GetCardInvoicesQuery(_card))).Value.Invoices;
        invoices.Single(i => i.ReferenceMonth == new DateOnly(2026, 11, 1)).Purchases.ShouldBe(150m);
        invoices.Where(i => i.ReferenceMonth == new DateOnly(2026, 10, 1)).Sum(i => i.Purchases).ShouldBe(0m);
    }

    [Fact]
    public async Task Card_data_is_validated_and_never_stores_more_than_last4()
    {
        await using var scope = Owner();
        (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Master", CardBrand.Mastercard, 1000m, 5, 15, Last4: "4111111111111111"))).Error.ShouldBe(CreditCardErrors.InvalidLast4);
        (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("visa itaú", CardBrand.Visa, 1000m, 5, 15))).Error.ShouldBe(CreditCardErrors.DuplicateName);
        (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Elo", CardBrand.Elo, 1000m, 32, 15))).Error.Type.ShouldBe(ErrorType.Validation);
        (await Purchase(scope, "Futura", 10m, new DateOnly(2026, 10, 25))).Error.Code.ShouldBe("CreditCard.PurchaseInFuture");
        (await Purchase(scope, "Muitas", 100m, new DateOnly(2026, 10, 15), 25)).Error.Type.ShouldBe(ErrorType.Validation);

        await Purchase(scope, "Mercado", 10m, new DateOnly(2026, 10, 15));
        (await scope.HandleAsync<DeleteCreditCardCommand, Result>(new DeleteCreditCardCommand(_card))).Error.ShouldBe(CreditCardErrors.HasTransactions);
    }

    [Fact]
    public async Task Other_workspace_cards_are_out_of_reach()
    {
        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        Guid foreignCard;
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            foreignCard = (await scope.HandleAsync<CreateCreditCardCommand, Result<Guid>>(new CreateCreditCardCommand("Secreto", CardBrand.Visa, 1000m, 5, 15))).Value;
        }

        await using var mine = Owner();
        (await QueryAsync(mine, new GetCardInvoicesQuery(foreignCard))).Error.ShouldBe(CreditCardErrors.NotFound);
        (await mine.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(foreignCard, "x", 10m, new DateOnly(2026, 10, 15), _groceries))).Error.ShouldBe(CreditCardErrors.NotActive);
        (await mine.HandleAsync<PayInvoiceCommand, Result<Guid>>(new PayInvoiceCommand(foreignCard, new DateOnly(2026, 11, 1), _itau, 10m))).Error.ShouldBe(CreditCardErrors.NotFound);
        (await QueryAsync(mine, new GetCreditCardsQuery())).Value.Cards.ShouldHaveSingleItem().Name.ShouldBe("Visa Itaú");
    }

    [Fact]
    public async Task Api_card_purchase_and_invoice_payment()
    {
        using var client = Client(_factory);
        await LoginAsync(client, "dono@exemplo.com", Password);
        var ct = TestContext.Current.CancellationToken;
        var baseUrl = $"api/v1/workspaces/{_family.Id}/credit-cards";

        (await client.PostAsJsonAsync($"{baseUrl}/{_card}/purchases", new { description = "TV", amount = 3000m, date = new DateOnly(2026, 10, 15), categoryId = _groceries, installments = 3 }, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var invoices = await client.GetStringAsync($"{baseUrl}/{_card}/invoices", ct);
        invoices.ShouldContain("\"purchases\":1000");

        (await client.PostAsJsonAsync($"{baseUrl}/{_card}/invoices/2026-11/payments", new { accountId = _itau, amount = 1000m }, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PostAsJsonAsync($"{baseUrl}/{_card}/invoices/novembro/payments", new { accountId = _itau, amount = 1m }, ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync(baseUrl, new { name = "Nubank", brand = "Mastercard", creditLimit = 5000m, closingDay = 28, dueDay = 5 }, ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    private AsyncServiceScope Owner() => ActingAs.Scope(_factory, _owner.Id, _family.Id);

    private Task<Result<Guid>> Purchase(AsyncServiceScope scope, string description, decimal amount, DateOnly date, int installments = 1) =>
        scope.HandleAsync<CreateCardPurchaseCommand, Result<Guid>>(new CreateCardPurchaseCommand(_card, description, amount, date, _groceries, installments));

    private static Task<TResult> QueryAsync<TResult>(AsyncServiceScope scope, IQuery<TResult> query)
        where TResult : Result
    {
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(query.GetType(), typeof(TResult));
        var handler = scope.ServiceProvider.GetRequiredService(handlerType);
        return (Task<TResult>)handlerType.GetMethod("Handle")!.Invoke(handler, [query, TestContext.Current.CancellationToken])!;
    }
}
