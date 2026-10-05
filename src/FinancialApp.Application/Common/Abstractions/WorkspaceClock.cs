using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Common.Abstractions;

/// <summary>
/// "Hoje" no fuso do workspace atual (CLAUDE.md §5: padrão America/Sao_Paulo). Datas financeiras nunca usam o
/// relógio do servidor diretamente: 23h em Brasília já é amanhã em UTC.
/// </summary>
public sealed class WorkspaceClock(IAppDbContext db, ITenantContext tenant, TimeProvider clock)
{
    private TimeZoneInfo? _zone;

    public async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        DateOnly.FromDateTime((await NowAsync(cancellationToken)).DateTime);

    /// <summary>Instante atual no fuso do workspace (para exibir, por exemplo, a hora de geração de um arquivo).</summary>
    public async Task<DateTimeOffset> NowAsync(CancellationToken cancellationToken)
    {
        if (_zone is null)
        {
            var zoneId = await db.Set<Workspace>().AsNoTracking()
                .Where(w => w.Id == tenant.WorkspaceId)
                .Select(w => w.TimeZoneId)
                .SingleAsync(cancellationToken);
            _zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        }

        return TimeZoneInfo.ConvertTime(clock.GetUtcNow(), _zone);
    }
}
