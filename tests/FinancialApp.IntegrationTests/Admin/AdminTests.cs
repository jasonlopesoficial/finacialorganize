using System.Security.Claims;
using System.Text.Json;
using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Admin;
using FinancialApp.Infrastructure.Billing;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Tenancy;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Admin;

/// <summary>Área da plataforma (FIN-087..090): só equipe, só com 2FA na sessão, sem dados financeiros.</summary>
public sealed class AdminTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db);

    public ValueTask InitializeAsync() => new(db.ResetAsync());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Customers_cannot_open_admin_and_staff_without_2fa_sees_only_the_requirement()
    {
        var ct = TestContext.Current.CancellationToken;
        await CreateAsync(_factory, "cliente@exemplo.com");
        var customer = Client(_factory);
        await LoginAsync(customer, "cliente@exemplo.com", Password);
        var denied = await customer.GetAsync(new Uri("/admin", UriKind.Relative), ct);
        denied.Headers.Location!.ToString().ShouldContain("Account/AccessDenied");
        (await SsrForm.ReadHtmlAsync(await customer.GetAsync(denied.Headers.Location, ct), ct)).ShouldContain("Acesso negado");

        var staff = await CreateAsync(_factory, "equipe@exemplo.com");
        await GrantAsync(staff, PlatformRoles.Admin);
        var client = Client(_factory);
        await LoginAsync(client, "equipe@exemplo.com", Password);
        var html = await SsrForm.ReadHtmlAsync(await client.GetAsync(new Uri("/admin", UriKind.Relative), ct), ct);

        html.ShouldContain("Verificação em duas etapas obrigatória");
        html.ShouldNotContain("Receita recorrente");
    }

    [Fact]
    public async Task Fin090_overview_counts_mrr_from_active_subscriptions()
    {
        for (var i = 0; i < 3; i++)
        {
            var owner = await CreateAsync(_factory, $"dono{i}@exemplo.com", withWorkspace: false);
            var workspace = await TestWorkspaces.CreateAsync(db, owner.Id, $"Casa {i}");
            if (i < 2)
            {
                await using var context = db.CreateContext(workspace.Id);
                var subscription = await context.Set<Subscription>().SingleAsync(TestContext.Current.CancellationToken);
                subscription.PaymentApproved(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(1)).IsSuccess.ShouldBeTrue();
                await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            }
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var overview = await scope.ServiceProvider.GetRequiredService<AdminDirectory>().GetOverviewAsync(TestContext.Current.CancellationToken);

        overview.MonthlyRecurringRevenue.ShouldBe(39.80m);
        overview.SubscriptionsByStatus[SubscriptionStatus.Active].ShouldBe(2);
        overview.SubscriptionsByStatus[SubscriptionStatus.Trialing].ShouldBe(1);
        overview.TrialsStartedLast30Days.ShouldBe(3);
        overview.ConversionsLast30Days.ShouldBe(2);
    }

    [Fact]
    public async Task Fin087_workspace_view_shows_members_and_subscription_and_is_audited()
    {
        var member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        var owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        var workspace = await TestWorkspaces.CreateAsync(db, owner.Id, "Família Silva", WorkspaceType.Family, (member.Id, WorkspaceRole.Member));
        var admin = await CreateAsync(_factory, "equipe@exemplo.com");

        await using var scope = _factory.Services.CreateAsyncScope();
        var detail = (await scope.ServiceProvider.GetRequiredService<AdminDirectory>().GetWorkspaceAsync(workspace.Id, admin.Id, TestContext.Current.CancellationToken))!;

        detail.OwnerEmail.ShouldBe("dono@exemplo.com");
        detail.Members.Count.ShouldBe(2);
        detail.Subscription!.Status.ShouldBe(SubscriptionStatus.Trialing);
        detail.Subscription.Last4.ShouldBe("4242");
        await using var read = db.CreateContext();
        (await read.AuditLogs.AnyAsync(a => a.Action == "admin.workspace.viewed" && a.EntityId == workspace.Id && a.ActorUserId == admin.Id, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Fin088_failed_webhook_is_reprocessed_idempotently_and_audited()
    {
        var evt = new GatewayWebhookEvent(PaymentProvider.Fake, "evt_1", GatewayEventType.PaymentApproved, "sub_inexistente", "pay_1", 19.90m, null, DateTimeOffset.UtcNow);
        var stored = new PaymentEvent
        {
            Provider = PaymentProvider.Fake,
            ExternalEventId = "evt_1",
            EventType = "PaymentApproved",
            Payload = JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            ReceivedAt = DateTimeOffset.UtcNow,
            ProcessingStatus = PaymentEventProcessing.Failed,
            Attempts = 8,
            LastError = "timeout",
        };
        await using (var context = db.CreateContext())
        {
            context.Add(stored);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var admin = await CreateAsync(_factory, "equipe@exemplo.com");
        await using var scope = _factory.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<AdminDirectory>();

        (await directory.ListWebhooksAsync(PaymentEventProcessing.Failed, TestContext.Current.CancellationToken)).Single().Id.ShouldBe(stored.Id);
        (await directory.ReprocessWebhookAsync(stored.Id, admin.Id, TestContext.Current.CancellationToken)).ShouldBeTrue();

        await using var read = db.CreateContext();
        var after = await read.Set<PaymentEvent>().SingleAsync(TestContext.Current.CancellationToken);
        after.ProcessingStatus.ShouldBe(PaymentEventProcessing.Ignored, "sem assinatura correspondente: processado e ignorado, sem efeito colateral");
        (await directory.ReprocessWebhookAsync(Guid.CreateVersion7(), admin.Id, TestContext.Current.CancellationToken)).ShouldBeFalse();
        (await read.AuditLogs.AnyAsync(a => a.Action == "admin.webhook.reprocessed", TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Fact]
    public async Task Fin089_flag_for_one_workspace_only_then_for_everyone()
    {
        var owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        var test = await TestWorkspaces.CreateAsync(db, owner.Id, "Teste");
        var other = await TestWorkspaces.CreateAsync(db, owner.Id, "Outro", WorkspaceType.Individual);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<FeatureFlagService>().SetAsync(FeatureFlagNames.DebtPlannerV2, false, [test.Id], owner.Id, TestContext.Current.CancellationToken);
        }

        (await EnabledAsync(test.Id)).ShouldBeTrue();
        (await EnabledAsync(other.Id)).ShouldBeFalse();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<FeatureFlagService>().SetAsync(FeatureFlagNames.DebtPlannerV2, true, [], owner.Id, TestContext.Current.CancellationToken);
        }

        (await EnabledAsync(other.Id)).ShouldBeTrue();
    }

    private async Task<bool> EnabledAsync(Guid workspaceId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(workspaceId);
        return await scope.ServiceProvider.GetRequiredService<IFeatureFlags>().IsEnabledAsync(FeatureFlagNames.DebtPlannerV2, TestContext.Current.CancellationToken);
    }

    private async Task GrantAsync(ApplicationUser user, string role)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await users.AddClaimAsync((await users.FindByIdAsync(user.Id.ToString()))!, new Claim(PlatformRoles.ClaimType, role));
    }
}
