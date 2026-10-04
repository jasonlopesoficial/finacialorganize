using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Auditing;
using FinancialApp.Infrastructure.Billing;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Admin;

/// <summary>Papéis da plataforma (claim do usuário, não do workspace). Suporte só consulta.</summary>
public static class PlatformRoles
{
    public const string ClaimType = "platform_role";
    public const string Admin = "PlatformAdmin";
    public const string Support = "PlatformSupport";
    public const string StaffPolicy = "PlatformStaff";
}

public sealed record AdminOverview(
    int Users,
    int SignupsLast30Days,
    int ActiveWorkspaces,
    IReadOnlyDictionary<SubscriptionStatus, int> SubscriptionsByStatus,
    decimal MonthlyRecurringRevenue,
    int TrialsStartedLast30Days,
    int ConversionsLast30Days,
    int CancellationsLast30Days,
    int FailedPaymentsLast30Days,
    int OnboardingsCompletedLast30Days,
    int WebhooksFailed,
    int WebhooksPending);

/// <summary>Contagens de um dia (fuso de Brasília) para os gráficos da visão geral. Sem valores financeiros dos clientes.</summary>
public sealed record AdminDailyActivity(DateOnly Date, int Signups, int Trials, int Conversions, int Cancellations);

public sealed record AdminUserRow(Guid Id, string Email, string FullName, DateTimeOffset CreatedAt, bool EmailConfirmed, bool TwoFactorEnabled, bool LockedOut, DateTimeOffset? DeletionRequestedAt, int Workspaces);

public sealed record AdminWorkspaceRow(Guid Id, string Name, WorkspaceType Type, WorkspaceStatus Status, DateTimeOffset CreatedAt, int Members, SubscriptionStatus? Subscription);

public sealed record AdminMemberRow(string DisplayName, string? Email, WorkspaceRole Role, MemberStatus Status, DateTimeOffset JoinedAt);

public sealed record AdminSubscriptionView(SubscriptionStatus Status, DateTimeOffset TrialEndsAt, DateTimeOffset? CurrentPeriodEnd, DateTimeOffset? CanceledAt, int FailedPaymentCount, string Brand, string Last4);

public sealed record AdminWorkspaceDetail(AdminWorkspaceRow Workspace, string OwnerEmail, IReadOnlyList<AdminMemberRow> Members, AdminSubscriptionView? Subscription);

public sealed record AdminWebhookRow(Guid Id, PaymentProvider Provider, string EventType, DateTimeOffset ReceivedAt, PaymentEventProcessing Status, int Attempts, string? LastError, string? Outcome);

/// <summary>
/// Consultas da área administrativa (FIN-087/088/090). Atravessam workspaces por natureza, por isso estão na allowlist
/// do filtro de tenant — e só leem cadastro, membros, assinatura do SaaS, pagamentos da assinatura e webhooks.
/// Nunca contas, lançamentos, cartões, dívidas, orçamentos ou perfil financeiro (teste de arquitetura).
/// Toda leitura de um workspace específico é auditada.
/// </summary>
public sealed class AdminDirectory(AppDbContext db, IAuditService audit, PaymentEventProcessor processor, TimeProvider clock)
{
    private static readonly string[] TenantFilter = [QueryFilters.Tenant];

    public async Task<AdminOverview> GetOverviewAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = now.AddDays(-30);
        var subscriptions = db.Set<Subscription>().IgnoreQueryFilters(TenantFilter);
        var byStatus = await subscriptions.GroupBy(s => s.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new AdminOverview(
            await db.Users.CountAsync(u => u.PurgedAt == null, ct),
            await db.Users.CountAsync(u => u.CreatedAt >= since, ct),
            await db.Set<Workspace>().CountAsync(w => w.Status == WorkspaceStatus.Active, ct),
            byStatus.ToDictionary(x => x.Key, x => x.Count),
            await subscriptions.Where(s => s.Status == SubscriptionStatus.Active).SumAsync(s => s.Price.Amount, ct),
            await subscriptions.CountAsync(s => s.TrialStartedAt >= since, ct),
            await subscriptions.CountAsync(s => s.SubscriptionStartedAt >= since, ct),
            await subscriptions.CountAsync(s => s.CanceledAt >= since, ct),
            await db.Set<Payment>().IgnoreQueryFilters(TenantFilter).CountAsync(p => p.Status == PaymentStatus.Rejected && p.AttemptedAt >= since, ct),
            await db.Set<AuditLog>().CountAsync(a => a.Action == "onboarding.completed" && a.OccurredAt >= since, ct),
            await db.Set<PaymentEvent>().CountAsync(e => e.ProcessingStatus == PaymentEventProcessing.Failed, ct),
            await db.Set<PaymentEvent>().CountAsync(e => e.ProcessingStatus == PaymentEventProcessing.Pending, ct));
    }

    /// <summary>Limite de linhas das listagens (a grade pagina, ordena e filtra no navegador).</summary>
    public const int ListLimit = 1000;

    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Atividade diária dos últimos <paramref name="days"/> dias, incluindo hoje (dias sem eventos vêm zerados).</summary>
    public async Task<IReadOnlyList<AdminDailyActivity>> GetActivityAsync(int days, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Brasilia).DateTime);
        var first = today.AddDays(-(days - 1));
        var since = now.AddDays(-days - 1);
        var subscriptions = db.Set<Subscription>().IgnoreQueryFilters(TenantFilter).AsNoTracking();

        var signups = await db.Users.Where(u => u.CreatedAt >= since).Select(u => u.CreatedAt).ToListAsync(ct);
        var trials = await subscriptions.Where(s => s.TrialStartedAt >= since).Select(s => s.TrialStartedAt).ToListAsync(ct);
        var conversions = await subscriptions.Where(s => s.SubscriptionStartedAt >= since).Select(s => s.SubscriptionStartedAt!.Value).ToListAsync(ct);
        var cancellations = await subscriptions.Where(s => s.CanceledAt >= since).Select(s => s.CanceledAt!.Value).ToListAsync(ct);

        Dictionary<DateOnly, int> ByDay(IEnumerable<DateTimeOffset> instants) =>
            instants.GroupBy(i => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(i, Brasilia).DateTime)).ToDictionary(g => g.Key, g => g.Count());

        var (s1, s2, s3, s4) = (ByDay(signups), ByDay(trials), ByDay(conversions), ByDay(cancellations));
        return [.. Enumerable.Range(0, days).Select(i => first.AddDays(i))
            .Select(d => new AdminDailyActivity(d, s1.GetValueOrDefault(d), s2.GetValueOrDefault(d), s3.GetValueOrDefault(d), s4.GetValueOrDefault(d)))];
    }

    public async Task<IReadOnlyList<AdminUserRow>> SearchUsersAsync(string? term, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var query = db.Users.AsNoTracking().Where(u => u.PurgedAt == null);
        if (!string.IsNullOrWhiteSpace(term))
        {
            var normalized = term.Trim().ToUpperInvariant();
            query = query.Where(u => u.NormalizedEmail!.Contains(normalized) || u.FullName.ToUpper().Contains(normalized));
        }

        var users = await query.OrderByDescending(u => u.CreatedAt).Take(ListLimit).ToListAsync(ct);
        var ids = users.Select(u => u.Id).ToList();
        var counts = await db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter)
            .Where(m => m.UserId != null && ids.Contains(m.UserId.Value) && m.Status == MemberStatus.Active)
            .GroupBy(m => m.UserId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return [.. users.Select(u => new AdminUserRow(u.Id, u.Email ?? string.Empty, u.FullName, u.CreatedAt, u.EmailConfirmed, u.TwoFactorEnabled, u.LockoutEnd > now, u.DeletionRequestedAt, counts.GetValueOrDefault(u.Id)))];
    }

    public async Task<IReadOnlyList<AdminWorkspaceRow>> SearchWorkspacesAsync(string? term, CancellationToken ct)
    {
        var query = db.Set<Workspace>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(term))
        {
            var normalized = term.Trim().ToUpper();
            query = query.Where(w => w.Name.ToUpper().Contains(normalized));
        }

        var workspaces = await query.OrderByDescending(w => w.CreatedAt).Take(ListLimit).ToListAsync(ct);
        return await RowsAsync(workspaces, ct);
    }

    public async Task<AdminWorkspaceDetail?> GetWorkspaceAsync(Guid workspaceId, Guid adminUserId, CancellationToken ct)
    {
        var workspace = await db.Set<Workspace>().AsNoTracking().SingleOrDefaultAsync(w => w.Id == workspaceId, ct);
        if (workspace is null)
        {
            return null;
        }

        var row = (await RowsAsync([workspace], ct))[0];
        var members = await db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter).AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId)
            .GroupJoin(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m, u })
            .SelectMany(x => x.u.DefaultIfEmpty(), (x, u) => new AdminMemberRow(x.m.DisplayName, u == null ? null : u.Email, x.m.Role, x.m.Status, x.m.JoinedAt))
            .ToListAsync(ct);
        var subscription = await db.Set<Subscription>().IgnoreQueryFilters(TenantFilter).AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var owner = await db.Users.Where(u => u.Id == workspace.OwnerUserId).Select(u => u.Email).SingleOrDefaultAsync(ct) ?? string.Empty;

        await audit.RecordAsync(new AuditEntry("admin.workspace.viewed", nameof(Workspace), workspaceId, ActorUserId: adminUserId), ct);
        return new AdminWorkspaceDetail(
            row,
            owner,
            members,
            subscription is null ? null : new AdminSubscriptionView(subscription.Status, subscription.TrialEndsAt, subscription.CurrentPeriodEnd, subscription.CanceledAt, subscription.FailedPaymentCount, subscription.PaymentMethod.Brand, subscription.PaymentMethod.Last4));
    }

    public async Task<IReadOnlyList<AdminWebhookRow>> ListWebhooksAsync(PaymentEventProcessing? status, CancellationToken ct)
    {
        var query = db.Set<PaymentEvent>().AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(e => e.ProcessingStatus == s);
        }

        return await query.OrderByDescending(e => e.ReceivedAt).Take(ListLimit)
            .Select(e => new AdminWebhookRow(e.Id, e.Provider, e.EventType, e.ReceivedAt, e.ProcessingStatus, e.Attempts, e.LastError, e.Outcome))
            .ToListAsync(ct);
    }

    /// <summary>FIN-088: volta o evento para a fila e processa já. O processamento é idempotente (inbox).</summary>
    public async Task<bool> ReprocessWebhookAsync(Guid eventId, Guid adminUserId, CancellationToken ct)
    {
        var evt = await db.Set<PaymentEvent>().SingleOrDefaultAsync(e => e.Id == eventId, ct);
        if (evt is null || evt.ProcessingStatus is not (PaymentEventProcessing.Failed or PaymentEventProcessing.Ignored))
        {
            return false;
        }

        evt.ProcessingStatus = PaymentEventProcessing.Pending;
        evt.Attempts = 0;
        evt.LastError = null;
        await db.SaveChangesAsync(ct);
        await processor.ProcessPendingAsync(ct);
        await audit.RecordAsync(new AuditEntry("admin.webhook.reprocessed", nameof(PaymentEvent), eventId, ActorUserId: adminUserId), ct);
        return true;
    }

    private async Task<IReadOnlyList<AdminWorkspaceRow>> RowsAsync(IReadOnlyList<Workspace> workspaces, CancellationToken ct)
    {
        var ids = workspaces.Select(w => w.Id).ToList();
        var members = await db.Set<WorkspaceMember>().IgnoreQueryFilters(TenantFilter)
            .Where(m => ids.Contains(m.WorkspaceId) && m.Status == MemberStatus.Active)
            .GroupBy(m => m.WorkspaceId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var subscriptions = await db.Set<Subscription>().IgnoreQueryFilters(TenantFilter)
            .Where(s => ids.Contains(s.WorkspaceId))
            .Select(s => new { s.WorkspaceId, s.Status, s.CreatedAt })
            .ToListAsync(ct);
        var latest = subscriptions.GroupBy(s => s.WorkspaceId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.CreatedAt).First().Status);
        return [.. workspaces.Select(w => new AdminWorkspaceRow(w.Id, w.Name, w.Type, w.Status, w.CreatedAt, members.GetValueOrDefault(w.Id), latest.TryGetValue(w.Id, out var status) ? status : null))];
    }
}
