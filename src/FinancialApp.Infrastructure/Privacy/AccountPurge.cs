using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Imports;
using FinancialApp.Domain.Notifications;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Privacy;

/// <summary>
/// Apaga de fato os dados financeiros do workspace atual (tenant), inclusive os excluídos logicamente — por isso é o
/// único ponto, além dos diretórios, autorizado a ignorar o filtro <see cref="QueryFilters.SoftDelete"/> (nunca o de
/// tenant). Cobrança (assinatura, pagamentos, histórico) é retida pelo prazo legal (NEEDS LEGAL VALIDATION).
/// </summary>
public sealed class WorkspaceDataPurger(AppDbContext db, ITenantContext tenant, TimeProvider clock, FinancialApp.Application.Transactions.IAttachmentStorage attachments)
{
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        string[] softDelete = [QueryFilters.SoftDelete];
        var deleted = 0;
        deleted += await db.Set<TransactionTag>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<TransactionSplit>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<TransactionShare>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Family.MemberSettlement>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<Attachment>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Wealth.AssetValuation>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Wealth.Asset>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Wealth.Liability>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Goals.GoalContribution>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Goals.Goal>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<DebtPlan>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<DebtPayment>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<DebtBalanceRecord>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Debt>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<BudgetAlert>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<BudgetItem>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Budget>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<CategorizationRule>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Transaction>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<ImportRow>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<ImportBatch>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<InstallmentPlan>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<CreditCardInvoice>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<CreditCard>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<OnboardingProfile>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<RecurringTransaction>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialSnapshot>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<FinancialApp.Domain.Insights.FinancialInsight>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<OnboardingChecklist>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Tag>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Category>().Where(c => c.ParentId != null).ExecuteDeleteAsync(ct);
        deleted += await db.Set<Category>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Account>().IgnoreQueryFilters(softDelete).ExecuteDeleteAsync(ct);
        deleted += await db.Set<Invitation>().ExecuteDeleteAsync(ct);
        deleted += await db.Set<Notification>().Where(n => n.WorkspaceId == tenant.WorkspaceId).ExecuteDeleteAsync(ct);

        var now = clock.GetUtcNow();
        foreach (var member in await db.Set<WorkspaceMember>().ToListAsync(ct))
        {
            member.Anonymize(now);
        }

        var workspace = await db.Set<Workspace>().SingleAsync(w => w.Id == tenant.WorkspaceId, ct);
        workspace.MarkDeleted();
        await db.SaveChangesAsync(ct);

        // Arquivos depois do banco: se algo falhar antes, os registros ainda apontam para eles e o job tenta de novo.
        await attachments.DeleteWorkspaceAsync(tenant.WorkspaceId, ct);
        return deleted;
    }

    /// <summary>Espaço de outra pessoa: só sai e deixa de guardar o nome (os lançamentos que criou são da família).</summary>
    public async Task LeaveAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        foreach (var member in await db.Set<WorkspaceMember>().Where(m => m.UserId == userId).ToListAsync(ct))
        {
            member.Anonymize(now);
        }

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Job diário (FIN-093): passada a carência, elimina os dados financeiros dos espaços de que a pessoa é dona,
/// tira o nome dela dos demais e anonimiza o cadastro. Consentimentos, auditoria e cobrança ficam (retenção legal).
/// </summary>
public sealed partial class AccountPurgeJob(
    AppDbContext db,
    IWorkspaceDirectory directory,
    IWorkspaceScopeRunner scopes,
    IAuditService audit,
    TimeProvider clock,
    ILogger<AccountPurgeJob> logger)
{
    public const string RecurringJobId = "account-purge";
    public const string Cron = "30 3 * * *";

    /// <returns>Contas anonimizadas.</returns>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var due = clock.GetUtcNow() - PrivacyService.DeletionGracePeriod;
        var users = await db.Users.Where(u => u.DeletionRequestedAt != null && u.DeletionRequestedAt <= due && u.PurgedAt == null).ToListAsync(ct);
        var purged = 0;
        foreach (var user in users)
        {
            try
            {
                await PurgeAsync(user, ct);
                purged++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, user.Id);
            }
        }

        return purged;
    }

    private async Task PurgeAsync(ApplicationUser user, CancellationToken ct)
    {
        foreach (var membership in await directory.GetMembershipsAsync(user.Id, ct))
        {
            await scopes.RunAsync(
                membership.WorkspaceId,
                async sp =>
                {
                    var purger = sp.GetRequiredService<WorkspaceDataPurger>();
                    if (membership.Role == WorkspaceRole.Owner)
                    {
                        await purger.PurgeAsync(ct);
                    }
                    else
                    {
                        await purger.LeaveAsync(user.Id, ct);
                    }

                    return true;
                },
                ct);
        }

        var now = clock.GetUtcNow();
        await db.Set<DataExport>().Where(e => e.UserId == user.Id).ExecuteDeleteAsync(ct);
        await db.Set<Notification>().Where(n => n.UserId == user.Id).ExecuteDeleteAsync(ct);
        await db.UserTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct);
        await db.UserLogins.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct);
        await db.UserClaims.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct);

        var anonymous = $"excluido-{user.Id:N}@conta-excluida.invalid";
        user.FullName = "Conta excluída";
        user.Email = anonymous;
        user.NormalizedEmail = anonymous.ToUpperInvariant();
        user.UserName = anonymous;
        user.NormalizedUserName = anonymous.ToUpperInvariant();
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.PhoneNumber = null;
        user.TwoFactorEnabled = false;
        user.LastWorkspaceId = null;
        user.ThemePreference = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.PurgedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(new AuditEntry(PrivacyActions.AccountPurged, "User", user.Id), ct);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao eliminar os dados da conta {UserId}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid userId);
}
