using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Caching.Memory;

namespace FinancialApp.Infrastructure.Admin;

/// <summary>Flag ligada para todos ou para uma lista de workspaces (filtro por workspace, FIN-089).</summary>
public sealed class FeatureFlag
{
    public required string Name { get; init; }

    public bool EnabledForAll { get; set; }

    public List<Guid> WorkspaceIds { get; set; } = [];

    public DateTimeOffset UpdatedAt { get; set; }

    public Guid? UpdatedByUserId { get; set; }
}

internal sealed class FeatureFlagConfiguration : IEntityTypeConfiguration<FeatureFlag>
{
    public void Configure(EntityTypeBuilder<FeatureFlag> builder)
    {
        builder.ToTable("feature_flags", Schemas.Infra);
        builder.HasKey(x => x.Name);
        builder.Property(x => x.Name).HasMaxLength(60);
    }
}

/// <summary>
/// Implementação própria e enxuta (desvio registrado: sem <c>Microsoft.FeatureManagement</c> por ora). Cache de 30 s
/// por processo; a mudança vale para todos em até esse tempo.
/// </summary>
public sealed class FeatureFlagService(AppDbContext db, ITenantContext tenant, IMemoryCache cache, IAuditService audit, TimeProvider clock) : IFeatureFlags
{
    private const string CacheKey = "feature-flags";

    public async Task<bool> IsEnabledAsync(string flag, CancellationToken cancellationToken)
    {
        var flags = await LoadAsync(cancellationToken);
        return flags.TryGetValue(flag, out var value)
            && (value.EnabledForAll || (tenant.HasWorkspace && value.WorkspaceIds.Contains(tenant.WorkspaceId)));
    }

    public async Task<IReadOnlyList<FeatureFlag>> ListAsync(CancellationToken cancellationToken)
    {
        var stored = await db.Set<FeatureFlag>().AsNoTracking().ToDictionaryAsync(f => f.Name, cancellationToken);
        return [.. FeatureFlagNames.All.Select(f => stored.GetValueOrDefault(f.Name) ?? new FeatureFlag { Name = f.Name })];
    }

    public async Task SetAsync(string name, bool enabledForAll, IReadOnlyCollection<Guid> workspaceIds, Guid adminUserId, CancellationToken cancellationToken)
    {
        if (FeatureFlagNames.All.All(f => f.Name != name))
        {
            throw new ArgumentException($"Flag desconhecida: {name}.", nameof(name));
        }

        var flag = await db.Set<FeatureFlag>().SingleOrDefaultAsync(f => f.Name == name, cancellationToken);
        if (flag is null)
        {
            flag = new FeatureFlag { Name = name };
            db.Set<FeatureFlag>().Add(flag);
        }

        flag.EnabledForAll = enabledForAll;
        flag.WorkspaceIds = [.. workspaceIds.Distinct()];
        flag.UpdatedAt = clock.GetUtcNow();
        flag.UpdatedByUserId = adminUserId;
        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(CacheKey);
        await audit.RecordAsync(new AuditEntry("admin.feature-flag.changed", "FeatureFlag", null, new Dictionary<string, string> { ["flag"] = name, ["all"] = enabledForAll.ToString(), ["workspaces"] = flag.WorkspaceIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ActorUserId: adminUserId), cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, FeatureFlag>> LoadAsync(CancellationToken cancellationToken) =>
        (await cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            return (IReadOnlyDictionary<string, FeatureFlag>)await db.Set<FeatureFlag>().AsNoTracking().ToDictionaryAsync(f => f.Name, cancellationToken);
        }))!;
}
