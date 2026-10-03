using System.Security.Cryptography;
using System.Text;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Infrastructure.Privacy;

/// <summary>Arquivo de exportação guardado por 24 horas; o token do link só existe em hash.</summary>
public sealed class DataExport
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required Guid UserId { get; init; }

    public required string TokenHash { get; init; }

    public required byte[] Content { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? DownloadedAt { get; set; }
}

internal sealed class DataExportConfiguration : IEntityTypeConfiguration<DataExport>
{
    public void Configure(EntityTypeBuilder<DataExport> builder)
    {
        builder.ToTable("data_exports", Schemas.Identity);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TokenHash).HasMaxLength(64);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.ExpiresAt);
    }
}

public sealed record ExportTicket(Guid ExportId, string Token, DateTimeOffset ExpiresAt);

public static class PrivacyActions
{
    public const string ExportRequested = "privacy.export.requested";
    public const string ExportDownloaded = "privacy.export.downloaded";
    public const string DeletionRequested = "privacy.account.deletion-requested";
    public const string AccountPurged = "privacy.account.purged";
}

public static class PrivacyErrors
{
    public static readonly Error WrongPassword = Error.Validation("Privacy.WrongPassword", "Senha incorreta.");
    public static readonly Error ExportNotFound = Error.NotFound("Privacy.ExportNotFound", "Link inválido ou expirado. Peça uma nova exportação.");
}

/// <summary>
/// Direitos do titular (LGPD art. 18, docs/12): exportar (FIN-092) e excluir a conta (FIN-093). Os dois exigem a
/// senha atual. Prazos e o que é retido por obrigação legal: NEEDS LEGAL VALIDATION.
/// </summary>
public sealed class PrivacyService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    PersonalDataExporter exporter,
    IWorkspaceDirectory directory,
    IWorkspaceScopeRunner scopes,
    IAuditService audit,
    TimeProvider clock)
{
    public static readonly TimeSpan ExportLifetime = TimeSpan.FromHours(24);
    public static readonly TimeSpan DeletionGracePeriod = TimeSpan.FromDays(30);

    public async Task<Result<ExportTicket>> RequestExportAsync(ApplicationUser user, string password, CancellationToken ct)
    {
        if (!await users.CheckPasswordAsync(user, password))
        {
            return PrivacyErrors.WrongPassword;
        }

        var now = clock.GetUtcNow();
        await db.Set<DataExport>().Where(e => e.ExpiresAt < now || e.UserId == user.Id).ExecuteDeleteAsync(ct);

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var export = new DataExport
        {
            UserId = user.Id,
            TokenHash = Hash(token),
            Content = await exporter.BuildAsync(user, ct),
            CreatedAt = now,
            ExpiresAt = now + ExportLifetime,
        };
        db.Set<DataExport>().Add(export);
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(new AuditEntry(PrivacyActions.ExportRequested, "User", user.Id, ActorUserId: user.Id), ct);
        return new ExportTicket(export.Id, token, export.ExpiresAt);
    }

    /// <summary>Só o próprio titular, logado, com o token do e-mail e dentro do prazo.</summary>
    public async Task<Result<byte[]>> DownloadExportAsync(Guid userId, Guid exportId, string? token, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var export = await db.Set<DataExport>().SingleOrDefaultAsync(e => e.Id == exportId && e.UserId == userId, ct);
        if (export is null || export.ExpiresAt < now || string.IsNullOrEmpty(token)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(export.TokenHash), Encoding.ASCII.GetBytes(Hash(token))))
        {
            return PrivacyErrors.ExportNotFound;
        }

        export.DownloadedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(new AuditEntry(PrivacyActions.ExportDownloaded, "User", userId, ActorUserId: userId), ct);
        return export.Content;
    }

    /// <summary>
    /// Bloqueia o acesso na hora e agenda a eliminação para depois da carência. Dono de espaço com outros membros
    /// precisa remover os membros (ou transferir a propriedade, quando existir) antes.
    /// </summary>
    public async Task<Result<DateTimeOffset>> RequestDeletionAsync(ApplicationUser user, string password, CancellationToken ct)
    {
        if (!await users.CheckPasswordAsync(user, password))
        {
            return PrivacyErrors.WrongPassword;
        }

        var memberships = await directory.GetMembershipsAsync(user.Id, ct);
        var owned = memberships.Where(m => m.Role == WorkspaceRole.Owner).Select(m => m.WorkspaceId).ToList();
        var shared = new List<Guid>();
        foreach (var workspaceId in owned)
        {
            var others = await scopes.RunAsync(
                workspaceId,
                sp => sp.GetRequiredService<AppDbContext>().Set<WorkspaceMember>().AnyAsync(m => m.UserId != user.Id && m.Status == MemberStatus.Active, ct),
                ct);
            if (others)
            {
                shared.Add(workspaceId);
            }
        }

        if (shared.Count > 0)
        {
            var names = memberships.Where(m => shared.Contains(m.WorkspaceId)).Select(m => $"\"{m.WorkspaceName}\"");
            return Error.Conflict("Privacy.OwnerWithMembers", $"Você é dono(a) de {string.Join(", ", names)}, que tem outros membros. Remova os membros em Membros antes de excluir sua conta, para ninguém perder o acesso sem aviso.");
        }

        // A assinatura dos espaços que só a pessoa usa é cancelada já (não há mais quem pague nem quem use).
        foreach (var workspaceId in owned)
        {
            await scopes.RunAsync(
                workspaceId,
                async sp => (await sp.GetRequiredService<FinancialApp.Application.Common.Messaging.ICommandHandler<FinancialApp.Application.Billing.CancelSubscriptionCommand, Result>>()
                    .Handle(new FinancialApp.Application.Billing.CancelSubscriptionCommand(), ct)).IsSuccess,
                ct);
        }

        var now = clock.GetUtcNow();
        user.DeletionRequestedAt = now;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        await users.UpdateAsync(user);
        await users.UpdateSecurityStampAsync(user);
        await audit.RecordAsync(new AuditEntry(PrivacyActions.DeletionRequested, "User", user.Id, ActorUserId: user.Id), ct);
        return now + DeletionGracePeriod;
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
