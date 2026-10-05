using FinancialApp.Application.Accounts;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Family;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Family;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Admin;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Family;

/// <summary>T-303: rateio com acerto atrás da flag FamilySharing, papéis, visão por membro e isolamento.</summary>
public sealed class FamilySharingTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private ApplicationUser _ana = null!;
    private ApplicationUser _viewer = null!;
    private Workspace _family = null!;
    private Dictionary<Guid, Guid> _memberOf = null!;
    private Guid _account;
    private Guid _rentCategory;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _ana = await CreateAsync(_factory, "ana@exemplo.com", withWorkspace: false);
        _viewer = await CreateAsync(_factory, "leitor@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_ana.Id, WorkspaceRole.Member), (_viewer.Id, WorkspaceRole.Viewer));
        await using var owner = As(_owner);
        await owner.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        _account = (await owner.HandleAsync<CreateAccountCommand, Result<Guid>>(new CreateAccountCommand("Itaú", AccountType.Checking, 10_000m, new DateOnly(2026, 1, 1)))).Value;
        await using var read = db.CreateContext(_family.Id);
        _rentCategory = await read.Set<Category>().Where(c => c.SystemKey == "expense.moradia.aluguel").Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        _memberOf = await read.Set<WorkspaceMember>().Where(m => m.UserId != null).ToDictionaryAsync(m => m.UserId!.Value, m => m.Id, TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Without_the_flag_family_features_are_unavailable()
    {
        await using var owner = As(_owner);
        (await QueryAsync(owner, new GetFamilyOverviewQuery())).Error.ShouldBe(FamilyErrors.Disabled);
        (await QueryAsync(owner, new GetShareOptionsQuery())).Value.Available.ShouldBeFalse();
        var rent = await RentAsync(owner);
        (await owner.HandleAsync<SetTransactionSharesCommand, Result>(new SetTransactionSharesCommand(rent, [new(Me(_owner), 900m), new(Me(_ana), 900m)])))
            .Error.ShouldBe(FamilyErrors.Disabled);
    }

    [Fact]
    public async Task Rent_split_half_and_half_then_ana_settles_and_the_family_is_even()
    {
        await EnableFlagAsync(_family.Id);
        var today = new DateOnly(2026, 1, 10);
        Guid rent;
        await using (var owner = As(_owner))
        {
            rent = await RentAsync(owner);
            (await owner.HandleAsync<SetTransactionSharesCommand, Result>(new SetTransactionSharesCommand(rent, [new(Me(_owner), 900m), new(Me(_ana), 900m)]))).IsSuccess.ShouldBeTrue();
        }

        await using (var viewer = As(_viewer))
        {
            var overview = (await QueryAsync(viewer, new GetFamilyOverviewQuery(new DateOnly(2026, 1, 1)))).Value;
            overview.Transfers.ShouldHaveSingleItem().Amount.ShouldBe(900m);
            overview.Transfers[0].FromMemberId.ShouldBe(Me(_ana));
            var ownerView = overview.Members.Single(m => m.MemberId == Me(_owner));
            ownerView.Paid.ShouldBe(1800m);
            ownerView.Consumption.ShouldBe(900m);
            overview.Members.Single(m => m.MemberId == Me(_ana)).Consumption.ShouldBe(900m);
            overview.Members.Single(m => m.MemberId == Me(_ana)).TopCategories.ShouldHaveSingleItem().Category.ShouldBe("Moradia");
            overview.RecentShared.ShouldHaveSingleItem().Shares.Count.ShouldBe(2);
            overview.CanRecordOwn.ShouldBeFalse();
            (await viewer.HandleAsync<RecordSettlementCommand, Result<Guid>>(new RecordSettlementCommand(Me(_ana), Me(_owner), 900m, today, null)))
                .Error.Code.ShouldBe("Workspace.PermissionDenied");
        }

        await using (var ana = As(_ana))
        {
            (await ana.HandleAsync<RecordSettlementCommand, Result<Guid>>(new RecordSettlementCommand(Me(_owner), Me(_viewer), 50m, today, null)))
                .Error.ShouldBe(FamilyErrors.NotYourSettlement, "Member só registra acertos de que participa");
            (await ana.HandleAsync<RecordSettlementCommand, Result<Guid>>(new RecordSettlementCommand(Me(_ana), Me(_owner), 900m, today, "Pix"))).IsSuccess.ShouldBeTrue();
            var settled = (await QueryAsync(ana, new GetFamilyOverviewQuery())).Value;
            settled.Transfers.ShouldBeEmpty();
            settled.Settlements.ShouldHaveSingleItem().CanDelete.ShouldBeTrue();
        }

        await using var audit = db.CreateContext(_family.Id);
        (await audit.AuditLogs.CountAsync(a => a.Action.StartsWith("family."), TestContext.Current.CancellationToken)).ShouldBe(2);
    }

    [Fact]
    public async Task Other_workspaces_cannot_see_or_join_the_split()
    {
        await EnableFlagAsync(_family.Id);
        var stranger = await CreateAsync(_factory, "estranho@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra família", WorkspaceType.Family);
        await EnableFlagAsync(_family.Id, other.Id);
        Guid strangerMember;
        await using (var read = db.CreateContext(other.Id))
        {
            strangerMember = await read.Set<WorkspaceMember>().Select(m => m.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        Guid settlement;
        await using (var owner = As(_owner))
        {
            var rent = await RentAsync(owner);
            (await owner.HandleAsync<SetTransactionSharesCommand, Result>(new SetTransactionSharesCommand(rent, [new(Me(_owner), 900m), new(strangerMember, 900m)])))
                .Error.ShouldBe(TransactionErrors.ShareMemberNotFound);
            settlement = (await owner.HandleAsync<RecordSettlementCommand, Result<Guid>>(new RecordSettlementCommand(Me(_ana), Me(_owner), 10m, new DateOnly(2026, 1, 2), null))).Value;
        }

        await using var foreign = ActingAs.Scope(_factory, stranger.Id, other.Id);
        (await QueryAsync(foreign, new GetFamilyOverviewQuery())).Value.Settlements.ShouldBeEmpty();
        (await foreign.HandleAsync<DeleteSettlementCommand, Result>(new DeleteSettlementCommand(settlement))).Error.ShouldBe(FamilyErrors.SettlementNotFound);
        (await foreign.HandleAsync<RecordSettlementCommand, Result<Guid>>(new RecordSettlementCommand(Me(_ana), strangerMember, 10m, new DateOnly(2026, 1, 2), null)))
            .Error.ShouldBe(FamilyErrors.MemberNotFound);
    }

    [Fact]
    public async Task Individual_workspaces_never_get_family_features()
    {
        var solo = await TestWorkspaces.CreateAsync(db, _owner.Id, "Só meu", WorkspaceType.Individual);
        await EnableFlagAsync(solo.Id);
        await using var scope = ActingAs.Scope(_factory, _owner.Id, solo.Id);
        (await QueryAsync(scope, new GetFamilyOverviewQuery())).Error.ShouldBe(FamilyErrors.Disabled);
    }

    [Fact]
    public async Task Card_purchase_records_who_paid_and_can_be_split()
    {
        await EnableFlagAsync(_family.Id);
        await using var owner = As(_owner);
        var card = (await owner.HandleAsync<FinancialApp.Application.CreditCards.CreateCreditCardCommand, Result<Guid>>(
            new FinancialApp.Application.CreditCards.CreateCreditCardCommand("Nubank", FinancialApp.Domain.CreditCards.CardBrand.Mastercard, 5000m, 5, 15))).Value;
        var purchase = (await owner.HandleAsync<FinancialApp.Application.CreditCards.CreateCardPurchaseCommand, Result<Guid>>(
            new FinancialApp.Application.CreditCards.CreateCardPurchaseCommand(card, "Farmácia", 90m, new DateOnly(2026, 1, 8), _rentCategory, ResponsibleMemberId: Me(_ana)))).Value;
        (await owner.HandleAsync<SetTransactionSharesCommand, Result>(new SetTransactionSharesCommand(purchase, [new(Me(_owner), 45m), new(Me(_ana), 45m)]))).IsSuccess.ShouldBeTrue();

        var overview = (await QueryAsync(owner, new GetFamilyOverviewQuery())).Value;
        var transfer = overview.Transfers.ShouldHaveSingleItem("Ana pagou a farmácia: o dono deve a parte dele");
        transfer.FromMemberId.ShouldBe(Me(_owner));
        transfer.ToMemberId.ShouldBe(Me(_ana));
        transfer.Amount.ShouldBe(45m);

        // Editar trocando quem pagou mantém a divisão e inverte o saldo.
        (await owner.HandleAsync<FinancialApp.Application.CreditCards.UpdateCardPurchaseCommand, Result>(
            new FinancialApp.Application.CreditCards.UpdateCardPurchaseCommand(purchase, "Farmácia", 90m, new DateOnly(2026, 1, 8), _rentCategory, ResponsibleMemberId: Me(_owner)))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(owner, new GetFamilyOverviewQuery())).Value.Transfers.ShouldHaveSingleItem().FromMemberId.ShouldBe(Me(_ana));
    }

    private Guid Me(ApplicationUser user) => _memberOf[user.Id];

    private async Task<Guid> RentAsync(AsyncServiceScope scope) =>
        (await scope.HandleAsync<CreateTransactionCommand, Result<Guid>>(
            new CreateTransactionCommand(TransactionType.Expense, "Aluguel", 1800m, new DateOnly(2026, 1, 5), true, _account, _rentCategory))).Value;

    private async Task EnableFlagAsync(params Guid[] workspaces)
    {
        await using var context = db.CreateContext(_family.Id);
        var flag = await context.Set<FeatureFlag>().SingleOrDefaultAsync(f => f.Name == FeatureFlagNames.FamilySharing, TestContext.Current.CancellationToken);
        if (flag is null)
        {
            context.Set<FeatureFlag>().Add(new FeatureFlag { Name = FeatureFlagNames.FamilySharing, WorkspaceIds = [.. workspaces], UpdatedAt = DateTimeOffset.UtcNow });
        }
        else
        {
            flag.WorkspaceIds = [.. workspaces];
        }

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        _factory.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove("feature-flags");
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
