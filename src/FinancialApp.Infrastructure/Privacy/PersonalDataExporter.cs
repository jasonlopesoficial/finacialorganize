using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Imports;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Privacy;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Infrastructure.Privacy;

/// <summary>
/// "Exportar meus dados" (FIN-092, LGPD art. 18): ZIP com JSON e CSV legíveis por máquina. Espaços em que a pessoa é
/// dona: todos os dados financeiros. Espaços de terceiros: só os lançamentos que ela criou (NEEDS LEGAL VALIDATION).
/// Cada espaço é lido no próprio tenant (filtro de isolamento ativo), sem atravessar workspaces.
/// </summary>
public sealed class PersonalDataExporter(AppDbContext db, IWorkspaceDirectory directory, IWorkspaceScopeRunner scopes, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public async Task<byte[]> BuildAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var memberships = await directory.GetMembershipsAsync(user.Id, cancellationToken);
        var consents = await db.Set<ConsentRecord>().AsNoTracking().Where(c => c.UserId == user.Id).OrderBy(c => c.AcceptedAt)
            .Select(c => new { c.DocumentType, c.DocumentVersion, c.AcceptedAt, c.IpAddress, c.UserAgent })
            .ToListAsync(cancellationToken);

        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "LEIA-ME.txt", Readme(clock.GetUtcNow()));
            Write(zip, "titular.json", JsonSerializer.Serialize(new
            {
                user.FullName,
                user.Email,
                user.EmailConfirmed,
                user.CreatedAt,
                user.TwoFactorEnabled,
                Consentimentos = consents,
                Espacos = memberships.Select(m => new { m.WorkspaceId, Nome = m.WorkspaceName, m.Type, Papel = m.Role }),
            }, Json));

            foreach (var membership in memberships)
            {
                var folder = $"espacos/{Slug(membership.WorkspaceName)}-{membership.WorkspaceId.ToString()[..8]}/";
                var files = await scopes.RunAsync(
                    membership.WorkspaceId,
                    sp => membership.Role == WorkspaceRole.Owner
                        ? OwnerFilesAsync(sp.GetRequiredService<AppDbContext>(), cancellationToken)
                        : CreatedByMeAsync(sp.GetRequiredService<AppDbContext>(), user.Id, cancellationToken),
                    cancellationToken);
                foreach (var (name, content) in files)
                {
                    Write(zip, folder + name, content);
                }
            }
        }

        return memory.ToArray();
    }

    private static async Task<IReadOnlyList<(string Name, string Content)>> OwnerFilesAsync(AppDbContext db, CancellationToken ct)
    {
        var categories = await db.Set<Category>().AsNoTracking().ToListAsync(ct);
        var names = categories.ToDictionary(c => c.Id, c => c.Name);
        var accounts = await db.Set<Account>().AsNoTracking().ToListAsync(ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var cards = await db.Set<CreditCard>().AsNoTracking().ToListAsync(ct);
        var cardNames = cards.ToDictionary(c => c.Id, c => c.Name);
        var transactions = await db.Set<Transaction>().AsNoTracking().OrderBy(t => t.Date).ToListAsync(ct);
        var transactionNames = transactions.ToDictionary(t => t.Id, t => $"{t.Date:yyyy-MM-dd} {t.Description}");
        var attachments = await db.Set<Attachment>().AsNoTracking().OrderBy(a => a.CreatedAt).ToListAsync(ct);
        var memberNames = await db.Set<FinancialApp.Domain.Workspaces.WorkspaceMember>().AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.DisplayName, ct);
        var shares = await db.Set<TransactionShare>().AsNoTracking().ToListAsync(ct);
        var settlements = await db.Set<FinancialApp.Domain.Family.MemberSettlement>().AsNoTracking().OrderBy(s => s.Date).ToListAsync(ct);
        var recurring = await db.Set<RecurringTransaction>().AsNoTracking().ToListAsync(ct);
        var debts = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).ToListAsync(ct);
        var plans = await db.Set<DebtPlan>().AsNoTracking().OrderBy(p => p.CreatedAt).ToListAsync(ct);
        var assets = await db.Set<FinancialApp.Domain.Wealth.Asset>().AsNoTracking().Include(a => a.Valuations).ToListAsync(ct);
        var liabilities = await db.Set<FinancialApp.Domain.Wealth.Liability>().AsNoTracking().ToListAsync(ct);
        var goals = await db.Set<FinancialApp.Domain.Goals.Goal>().AsNoTracking().Include(g => g.Contributions).ToListAsync(ct);
        var budgets = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).OrderBy(b => b.Month).ToListAsync(ct);
        var rules = await db.Set<CategorizationRule>().AsNoTracking().ToListAsync(ct);
        var profile = await db.Set<OnboardingProfile>().AsNoTracking().SingleOrDefaultAsync(ct);
        var snapshots = await db.Set<FinancialSnapshot>().AsNoTracking().OrderBy(s => s.SnapshotDate).ToListAsync(ct);

        return
        [
            ("contas.csv", Csv(["nome", "tipo", "saldo_inicial", "data_saldo_inicial", "conta_no_total", "reserva_de_emergencia", "situacao"],
                accounts.Select(a => new object?[] { a.Name, a.Type, a.InitialBalance.Amount, a.InitialBalanceDate, a.IncludeInTotal, a.IsEmergencyReserve, a.Status }))),
            ("categorias.csv", Csv(["nome", "categoria_mae", "tipo", "classe", "arquivada"],
                categories.Select(c => new object?[] { c.Name, c.ParentId is { } p ? names.GetValueOrDefault(p) : null, c.Kind, c.ExpenseClass, c.Archived }))),
            ("cartoes.csv", Csv(["nome", "bandeira", "ultimos_4", "limite", "fechamento", "vencimento", "situacao"],
                cards.Select(c => new object?[] { c.Name, c.Brand, c.Last4, c.CreditLimit.Amount, c.ClosingDay, c.DueDay, c.Status }))),
            ("lancamentos.csv", Csv(["data", "competencia", "tipo", "descricao", "valor", "situacao", "conta", "cartao", "categoria", "origem", "observacoes", "excluido"],
                transactions.Select(t => new object?[]
                {
                    t.Date, t.CompetenceDate, t.Type, t.Description, t.Amount.Amount, t.Status,
                    t.AccountId is { } a ? accountNames.GetValueOrDefault(a) : null,
                    t.CreditCardId is { } c ? cardNames.GetValueOrDefault(c) : null,
                    t.CategoryId is { } k ? names.GetValueOrDefault(k) : null,
                    t.Source, t.Notes, t.IsDeleted,
                }))),
            ("anexos.csv", Csv(["lancamento", "arquivo", "tipo", "tamanho_bytes", "enviado_em"],
                attachments.Select(a => new object?[] { transactionNames.GetValueOrDefault(a.TransactionId), a.FileName, a.ContentType, a.SizeBytes, a.CreatedAt }))),
            ("rateios.csv", Csv(["lancamento", "membro", "parte"],
                shares.Select(p => new object?[] { transactionNames.GetValueOrDefault(p.TransactionId), memberNames.GetValueOrDefault(p.MemberId), p.Amount }))),
            ("acertos_entre_membros.csv", Csv(["data", "de", "para", "valor", "observacoes"],
                settlements.Select(x => new object?[] { x.Date, memberNames.GetValueOrDefault(x.FromMemberId), memberNames.GetValueOrDefault(x.ToMemberId), x.Amount, x.Notes }))),
            ("recorrencias.csv", Csv(["descricao", "tipo", "valor", "frequencia", "intervalo", "inicio", "fim", "situacao", "categoria"],
                recurring.Select(r => new object?[] { r.Description, r.Type, r.Amount.Amount, r.Frequency, r.Interval, r.StartDate, r.EndDate, r.Status, names.GetValueOrDefault(r.CategoryId) }))),
            ("dividas.csv", Csv(["credor", "tipo", "saldo", "data_saldo", "taxa", "periodo_taxa", "parcela", "minimo", "vencimento", "parcelas_restantes", "situacao"],
                debts.Select(d => new object?[] { d.Creditor, d.Type, d.CurrentBalance.Amount, d.BalanceReferenceDate, d.InterestRate, d.InterestRatePeriod, d.InstallmentAmount, d.MinimumPayment, d.DueDay, d.RemainingInstallments, d.Status }))),
            ("pagamentos_de_dividas.csv", Csv(["credor", "data", "valor", "amortizacao", "juros", "tipo"],
                debts.SelectMany(d => d.Payments.Select(p => new object?[] { d.Creditor, p.Date, p.Amount, p.Principal, p.Interest, p.Kind })))),
            ("metas.csv", Csv(["nome", "tipo", "alvo", "data_alvo", "valor_inicial", "aporte_mensal_planejado", "conta_vinculada", "situacao", "atingida_em"],
                goals.Select(g => new object?[] { g.Name, g.Type, g.TargetAmount, g.TargetDate, g.InitialAmount, g.PlannedMonthlyContribution, g.LinkedAccountId is { } a ? accountNames.GetValueOrDefault(a) : null, g.Status, g.AchievedOn }))),
            ("aportes_em_metas.csv", Csv(["meta", "data", "tipo", "valor", "observacoes"],
                goals.SelectMany(g => g.Contributions.Select(c => new object?[] { g.Name, c.Date, c.Kind, c.Amount, c.Notes })))),
            ("planos_de_quitacao.csv", Csv(["nome", "estrategia", "valor_mensal", "inicio", "ativo", "meses", "sem_dividas_em", "juros_previstos", "versao_do_motor"],
                plans.Select(p => new object?[] { p.Name, p.Strategy, p.MonthlyBudget, p.StartMonth, p.IsActive, p.Summary.Months, p.Summary.DebtFreeMonth, p.Summary.TotalInterest, p.EngineVersion }))),
            ("bens.csv", Csv(["nome", "tipo", "valor_atual", "data_avaliacao", "situacao", "observacoes"],
                assets.Select(a => new object?[] { a.Name, a.Type, a.CurrentValue, a.ValuationDate, a.Status, a.Notes }))),
            ("avaliacoes_de_bens.csv", Csv(["bem", "data", "valor"],
                assets.SelectMany(a => a.Valuations.Select(v => new object?[] { a.Name, v.ValuationDate, v.Value })))),
            ("passivos.csv", Csv(["nome", "saldo", "data_referencia", "situacao", "observacoes"],
                liabilities.Select(l => new object?[] { l.Name, l.CurrentBalance, l.ReferenceDate, l.Status, l.Notes }))),
            ("orcamentos.csv", Csv(["mes", "categoria", "planejado"],
                budgets.SelectMany(b => b.Items.Select(i => new object?[] { b.Month, names.GetValueOrDefault(i.CategoryId), i.Planned.Amount })))),
            ("regras_de_categorizacao.csv", Csv(["tipo", "texto", "categoria", "despesa"],
                rules.Select(r => new object?[] { r.MatchType, r.Pattern, names.GetValueOrDefault(r.CategoryId), r.IsExpense }))),
            ("perfil_financeiro.json", JsonSerializer.Serialize(profile is null ? null : new
            {
                profile.DeclaredMonthlyIncome,
                profile.IncomeType,
                profile.UsualIncomeDay,
                profile.DependentsCount,
                profile.DeclaredEssentialExpenses,
                profile.DeclaredCardMonthlyBill,
                profile.DeclaredEmergencyFund,
                profile.Goals,
                profile.CompletedAt,
            }, Json)),
            ("diagnosticos.json", "[" + string.Join(",", snapshots.Select(s => s.Metrics)) + "]"),
        ];
    }

    private static async Task<IReadOnlyList<(string Name, string Content)>> CreatedByMeAsync(AppDbContext db, Guid userId, CancellationToken ct)
    {
        var mine = await db.Set<Transaction>().AsNoTracking().Where(t => t.CreatedByUserId == userId).OrderBy(t => t.Date).ToListAsync(ct);
        return
        [
            ("lancamentos_criados_por_mim.csv", Csv(["data", "competencia", "tipo", "descricao", "valor", "situacao", "excluido"],
                mine.Select(t => new object?[] { t.Date, t.CompetenceDate, t.Type, t.Description, t.Amount.Amount, t.Status, t.IsDeleted }))),
        ];
    }

    /// <summary>CSV RFC 4180, UTF-8, vírgula como separador, ponto decimal e datas ISO (legível por máquina).</summary>
    internal static string Csv(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', headers));
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(',', row.Select(Cell)));
        }

        return builder.ToString();
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset dt => dt.ToString("O", CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            bool b => b ? "sim" : "nao",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(content);
        stream.Write(new UTF8Encoding(true).GetPreamble());
        stream.Write(bytes);
    }

    private static string Slug(string name)
    {
        var normalized = Domain.Common.TextNormalizer.Normalize(name);
        var slug = new string([.. normalized.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]).Trim('-');
        return slug.Length == 0 ? "espaco" : slug;
    }

    private static string Readme(DateTimeOffset now) => $"""
        Exportação dos seus dados
        Gerada em {now:yyyy-MM-dd HH:mm} (UTC).

        titular.json            Seus dados de cadastro, consentimentos aceitos e espaços de que participa.
        espacos/<nome>/         Um diretório por espaço financeiro.
          - Espaços em que você é dono(a): contas, categorias, cartões, lançamentos, recorrências, dívidas,
            orçamentos, regras de categorização, perfil financeiro e diagnósticos. Os comprovantes anexados
            aparecem em anexos.csv; os arquivos ficam disponíveis para download em cada lançamento.
          - Espaços de outras pessoas: os lançamentos que você criou.

        CSV: UTF-8, separador vírgula, ponto decimal, datas no formato AAAA-MM-DD.
        """;
}
