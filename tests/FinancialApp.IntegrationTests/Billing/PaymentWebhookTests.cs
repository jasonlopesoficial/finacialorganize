using System.Net;
using System.Text;
using FinancialApp.Application.Billing;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Billing;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Jobs.Billing;
using FinancialApp.Infrastructure.Outbox;
using FinancialApp.Infrastructure.Payments.Fake;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Billing;

public sealed class PaymentWebhookTests(PostgresFixture db) : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(Start);
    private FinancialAppFactory _factory = null!;
    private ApplicationUser _owner = null!;
    private Workspace _workspace = null!;
    private string _externalId = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _factory = new FinancialAppFactory(db, configureServices: s => s.Replace(ServiceDescriptor.Singleton<TimeProvider>(_clock)));
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _workspace = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, withSubscription: false);
        await using var context = db.CreateContext(_workspace.Id);
        var trial = TestWorkspaces.TrialFor(_workspace.Id, _owner.Id, Start);
        context.Add(trial);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        _externalId = trial.ExternalSubscriptionId;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Invalid_signature_is_rejected_with_401_and_nothing_is_stored()
    {
        var (body, _) = Gateway.CreateWebhook(GatewayEventType.PaymentApproved, _externalId, Start.AddDays(30), 19.90m);

        var response = await PostAsync("fake", body, "assinatura-forjada");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await CountEventsAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Unknown_provider_is_404()
    {
        var (body, signature) = Gateway.CreateWebhook(GatewayEventType.PaymentApproved, _externalId, Start.AddDays(30), 19.90m);
        (await PostAsync("stripe", body, signature)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Duplicate_delivery_is_accepted_once_and_applied_once()
    {
        var (body, signature) = Gateway.CreateWebhook(GatewayEventType.PaymentApproved, _externalId, Start.AddDays(30), 19.90m);

        (await PostAsync("fake", body, signature)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PostAsync("fake", body, signature)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await CountEventsAsync()).ShouldBe(1);

        _clock.SetUtcNow(Start.AddDays(30).AddMinutes(1));
        (await ProcessAsync()).ShouldBe(1);
        (await ProcessAsync()).ShouldBe(0, "nada pendente");

        await using var read = db.CreateContext(_workspace.Id);
        var subscription = await read.Set<Subscription>().SingleAsync(TestContext.Current.CancellationToken);
        subscription.Status.ShouldBe(SubscriptionStatus.Active);
        subscription.CurrentPeriodEnd.ShouldBe(Start.AddDays(30).AddMonths(1));
        (await read.Set<Payment>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(1);
        (await read.OutboxMessages.CountAsync(m => m.Type == "billing.payment-received.v1", TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    [Fact]
    public async Task Out_of_order_event_is_ignored_but_payment_attempt_is_kept()
    {
        var approved = Gateway.CreateWebhook(GatewayEventType.PaymentApproved, _externalId, Start.AddDays(30).AddHours(2), 19.90m);
        var olderRejection = Gateway.CreateWebhook(GatewayEventType.PaymentRejected, _externalId, Start.AddDays(30), 19.90m, "insufficient_funds");
        await PostAsync("fake", approved.Body, approved.Signature);
        await ProcessAsync();
        await PostAsync("fake", olderRejection.Body, olderRejection.Signature);
        await ProcessAsync();

        await using var read = db.CreateContext(_workspace.Id);
        (await read.Set<Subscription>().SingleAsync(TestContext.Current.CancellationToken)).Status.ShouldBe(SubscriptionStatus.Active);
        (await read.Set<Payment>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(2);
        var events = await read.Set<PaymentEvent>().OrderBy(e => e.ReceivedAt).ToListAsync(TestContext.Current.CancellationToken);
        events.Select(e => e.ProcessingStatus).ShouldBe([PaymentEventProcessing.Processed, PaymentEventProcessing.Ignored]);
        events[1].Outcome.ShouldBe(BillingErrors.OutOfOrder.Code);
    }

    [Fact]
    public async Task Event_for_unknown_subscription_is_ignored()
    {
        var (body, signature) = Gateway.CreateWebhook(GatewayEventType.PaymentApproved, "fake_sub_inexistente", Start.AddDays(30), 19.90m);
        await PostAsync("fake", body, signature);
        await ProcessAsync();

        await using var read = db.CreateContext(_workspace.Id);
        var evt = await read.Set<PaymentEvent>().SingleAsync(TestContext.Current.CancellationToken);
        evt.ProcessingStatus.ShouldBe(PaymentEventProcessing.Ignored);
        evt.Outcome.ShouldBe("Subscription.NotFound");
    }

    [Fact]
    public async Task Rejected_charge_then_daily_job_suspends_after_grace_and_owner_is_emailed()
    {
        var rejected = Gateway.CreateWebhook(GatewayEventType.PaymentRejected, _externalId, Start.AddDays(30), 19.90m, "insufficient_funds");
        await PostAsync("fake", rejected.Body, rejected.Signature);
        _clock.SetUtcNow(Start.AddDays(30).AddMinutes(1));
        await ProcessAsync();

        _clock.SetUtcNow(Start.AddDays(36));
        (await RunDailyJobAsync()).ShouldBe(0, "ainda na tolerância");
        _clock.SetUtcNow(Start.AddDays(37).AddMinutes(1));
        (await RunDailyJobAsync()).ShouldBe(1);
        (await RunDailyJobAsync()).ShouldBe(0, "idempotente");

        await using (var read = db.CreateContext(_workspace.Id))
        {
            (await read.Set<Subscription>().SingleAsync(TestContext.Current.CancellationToken)).Status.ShouldBe(SubscriptionStatus.Suspended);
        }

        await DrainOutboxAsync();
        var subjects = _factory.Emails.Sent.Where(m => m.To == "dono@exemplo.com").Select(m => m.Subject).ToList();
        subjects.ShouldContain("Não conseguimos processar o pagamento");
        subjects.ShouldContain("Assinatura suspensa: acesso somente leitura");
        _factory.Emails.LastTo("dono@exemplo.com").TextBody.ShouldContain("https://localhost/assinatura");
    }

    [Fact]
    public async Task Daily_job_sends_trial_reminder_once()
    {
        _clock.SetUtcNow(Start.AddDays(23));
        (await RunDailyJobAsync()).ShouldBe(1);
        (await RunDailyJobAsync()).ShouldBe(0);

        await DrainOutboxAsync();
        _factory.Emails.Sent.Count(m => m.Subject == "Seu período gratuito termina em 7 dias").ShouldBe(1);
    }

    private FakePaymentGateway Gateway => _factory.Services.GetRequiredService<FakePaymentGateway>();

    private async Task<HttpResponseMessage> PostAsync(string provider, string body, string signature)
    {
        using var client = _factory.CreateClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        content.Headers.Add(FakePaymentGateway.SignatureHeader, signature);
        return await client.PostAsync(new Uri($"/webhooks/payments/{provider}", UriKind.Relative), content, TestContext.Current.CancellationToken);
    }

    private async Task<int> ProcessAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentEventProcessor>().ProcessPendingAsync(TestContext.Current.CancellationToken);
    }

    private async Task<int> RunDailyJobAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SubscriptionDailyCheckJob>().RunAsync(TestContext.Current.CancellationToken);
    }

    private async Task DrainOutboxAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        while (await scope.ServiceProvider.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(TestContext.Current.CancellationToken) > 0)
        {
        }
    }

    private async Task<int> CountEventsAsync()
    {
        await using var read = db.CreateContext(_workspace.Id);
        return await read.Set<PaymentEvent>().CountAsync(TestContext.Current.CancellationToken);
    }
}
