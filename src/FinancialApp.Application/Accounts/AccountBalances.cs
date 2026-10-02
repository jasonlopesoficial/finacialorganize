using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Accounts;

public sealed record AccountBalance(decimal Current, decimal Projected);

/// <summary>
/// Saldos calculados (não armazenados, docs/09 §8), numa única consulta agregada no banco:
/// <list type="bullet">
/// <item><b>Atual</b> (BR-ACC-004): saldo inicial + transações <i>pagas</i> com data entre <c>InitialBalanceDate</c> e hoje.
/// Pagas antes da data do saldo inicial já estão refletidas nele (BR-ACC-005).</item>
/// <item><b>Previsto</b> em D (BR-ACC-006): atual + pagas com data entre amanhã e D + <i>pendentes</i> com vencimento até D
/// (inclusive as atrasadas, que ainda vão sair do caixa). Recorrências e parcelas virtuais entram nas Fases F7/F8.</item>
/// </list>
/// Canceladas e excluídas nunca contam (BR-TXN-015).
/// </summary>
public static class AccountBalances
{
    public static async Task<IReadOnlyDictionary<Guid, AccountBalance>> ComputeAsync(IAppDbContext db, DateOnly today, DateOnly projectedUntil, CancellationToken cancellationToken)
    {
        var sums = await (
                from t in db.Set<Transaction>()
                join a in db.Set<Account>() on t.AccountId equals a.Id
                where t.Status != TransactionStatus.Canceled
                let signed = t.Type == TransactionType.Income || t.Type == TransactionType.Refund
                    || (t.Type == TransactionType.Transfer && t.TransferDirection == TransferDirection.In)
                    ? t.Amount.Amount
                    : -t.Amount.Amount
                group new { t.Status, t.Date, a.InitialBalanceDate, signed } by a.Id into g
                select new
                {
                    AccountId = g.Key,
                    Current = g.Sum(x => x.Status == TransactionStatus.Paid && x.Date >= x.InitialBalanceDate && x.Date <= today ? x.signed : 0m),
                    Projected = g.Sum(x =>
                        (x.Status == TransactionStatus.Paid && x.Date >= x.InitialBalanceDate && x.Date <= projectedUntil)
                        || (x.Status == TransactionStatus.Pending && x.Date <= projectedUntil)
                            ? x.signed
                            : 0m),
                })
            .ToListAsync(cancellationToken);

        return sums.ToDictionary(s => s.AccountId, s => new AccountBalance(s.Current, s.Projected));
    }

    public static AccountBalance For(Account account, IReadOnlyDictionary<Guid, AccountBalance> movements)
    {
        var moved = movements.GetValueOrDefault(account.Id) ?? new AccountBalance(0m, 0m);
        return new AccountBalance(account.InitialBalance.Amount + moved.Current, account.InitialBalance.Amount + moved.Projected);
    }

    /// <summary>Último dia do mês de <paramref name="day"/> (horizonte do "previsto do mês", FIN-022).</summary>
    public static DateOnly EndOfMonth(DateOnly day) => new(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month));
}
