using FinancialApp.Application.Billing;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Billing;

public sealed class SubscriptionLifecycleTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private Workspace _workspace = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _workspace = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, withSubscription: false);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Without_subscription_the_workspace_is_blocked_except_billing()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _workspace.Id);

        (await QueryAsync<GetMembersQuery, Result<MembersOverview>>(scope, new GetMembersQuery())).Error.Code.ShouldBe("Subscription.Required");
        (await QueryAsync<GetSubscriptionQuery, Result<SubscriptionView>>(scope, new GetSubscriptionQuery())).Value.Status.ShouldBeNull();
    }

    [Fact]
    public async Task Owner_starts_30_day_trial_with_tokenized_card_and_gets_full_access()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, _workspace.Id))
        {
            (await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true))).IsSuccess.ShouldBeTrue();
        }

        await using var read = db.CreateContext(_workspace.Id);
        var subscription = await read.Set<Subscription>().SingleAsync(ct);
        subscription.Status.ShouldBe(SubscriptionStatus.Trialing);
        subscription.PaymentMethod.Last4.ShouldBe("4242");
        (subscription.TrialEndsAt - subscription.TrialStartedAt).ShouldBe(TimeSpan.FromDays(30));
        (await read.OutboxMessages.AnyAsync(m => m.Type == "billing.trial-started.v1", ct)).ShouldBeTrue();

        await using var after = ActingAs.Scope(_factory, _owner.Id, _workspace.Id);
        (await QueryAsync<GetMembersQuery, Result<MembersOverview>>(after, new GetMembersQuery())).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Trial_is_refused_when_duplicated_already_used_declined_or_not_owner()
    {
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, _workspace.Id))
        {
            (await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_unknown", true))).Error.Code.ShouldBe("Payment.CardDeclined");
            (await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", false))).Error.Type.ShouldBe(ErrorType.Validation);
            (await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true))).IsSuccess.ShouldBeTrue();
            (await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true))).Error.ShouldBe(BillingErrors.AlreadySubscribed);
        }

        // Um trial por pessoa: o mesmo dono num segundo espaço não ganha outro período gratuito.
        var personal = await TestWorkspaces.CreateAsync(db, _owner.Id, "Pessoal", WorkspaceType.Individual, withSubscription: false);
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, personal.Id))
        {
            (await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true))).Error.ShouldBe(BillingErrors.TrialAlreadyUsed);
        }

        var admin = await CreateAsync(_factory, "admin@exemplo.com", withWorkspace: false);
        await AddMemberAsync(admin.Id, WorkspaceRole.Admin);
        await using var adminScope = ActingAs.Scope(_factory, admin.Id, _workspace.Id);
        (await adminScope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true))).Error.Code.ShouldBe("Workspace.PermissionDenied");
    }

    [Fact]
    public async Task Cancel_keeps_access_until_trial_end_and_card_can_be_replaced()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, _workspace.Id))
        {
            await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true));
            (await scope.HandleAsync<UpdatePaymentMethodCommand, Result>(new UpdatePaymentMethodCommand("fake_tok_master_ok"))).IsSuccess.ShouldBeTrue();
            (await scope.HandleAsync<CancelSubscriptionCommand, Result>(new CancelSubscriptionCommand())).IsSuccess.ShouldBeTrue();
        }

        await using var read = db.CreateContext(_workspace.Id);
        var subscription = await read.Set<Subscription>().SingleAsync(ct);
        subscription.Status.ShouldBe(SubscriptionStatus.Canceled);
        subscription.PaymentMethod.Last4.ShouldBe("4444");
        subscription.AccessAt(DateTimeOffset.UtcNow).ShouldBe(SubscriptionAccess.Full, "acesso até o fim do período gratuito");
    }

    [Fact]
    public async Task Suspended_workspace_is_read_only()
    {
        await using (var context = db.CreateContext(_workspace.Id))
        {
            var subscription = TestWorkspaces.TrialFor(_workspace.Id, _owner.Id, DateTimeOffset.UtcNow.AddDays(-40));
            subscription.PaymentRejected(DateTimeOffset.UtcNow.AddDays(-10));
            subscription.Suspend(DateTimeOffset.UtcNow.AddDays(-3), "GracePeriodExpired");
            context.Add(subscription);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var scope = ActingAs.Scope(_factory, _owner.Id, _workspace.Id);
        (await QueryAsync<GetMembersQuery, Result<MembersOverview>>(scope, new GetMembersQuery())).IsSuccess.ShouldBeTrue("leitura permitida");
        (await QueryAsync<GetSubscriptionQuery, Result<SubscriptionView>>(scope, new GetSubscriptionQuery())).Value.Access.ShouldBe(SubscriptionAccess.ReadOnly);
    }

    [Fact]
    public async Task Member_sees_status_but_not_billing_details()
    {
        await using (var scope = ActingAs.Scope(_factory, _owner.Id, _workspace.Id))
        {
            await scope.HandleAsync<StartTrialCommand, Result>(new StartTrialCommand("fake_tok_visa_ok", true));
        }

        var member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        await AddMemberAsync(member.Id, WorkspaceRole.Member);
        await using var memberScope = ActingAs.Scope(_factory, member.Id, _workspace.Id);

        var view = (await QueryAsync<GetSubscriptionQuery, Result<SubscriptionView>>(memberScope, new GetSubscriptionQuery())).Value;
        view.Status.ShouldBe(SubscriptionStatus.Trialing);
        view.CanManage.ShouldBeFalse();
        view.CardLast4.ShouldBeNull();
        view.CardBrand.ShouldBeNull();
        view.NextBillingAt.ShouldBeNull();
        view.Payments.ShouldBeEmpty();
        (await memberScope.HandleAsync<CancelSubscriptionCommand, Result>(new CancelSubscriptionCommand())).Error.Code.ShouldBe("Workspace.PermissionDenied");
    }

    private static Task<TResult> QueryAsync<TQuery, TResult>(AsyncServiceScope scope, TQuery query)
        where TQuery : FinancialApp.Application.Common.Messaging.IQuery<TResult>
        where TResult : Result =>
        scope.ServiceProvider.GetRequiredService<FinancialApp.Application.Common.Messaging.IQueryHandler<TQuery, TResult>>()
            .Handle(query, TestContext.Current.CancellationToken);

    private async Task AddMemberAsync(Guid userId, WorkspaceRole role)
    {
        await using var context = db.CreateContext(_workspace.Id);
        var workspace = await context.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == _workspace.Id, TestContext.Current.CancellationToken);
        workspace.AddMember(userId, "Admin", role, MemberRelationship.Adult, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
