using FinancialApp.Application.Budgets;
using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Health;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Engines.Simulation;
using FinancialApp.Domain.Goals;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Simulation;

/// <summary>
/// "Posso comprar?" (FIN-107/108): compara à vista agora, parcelado no cartão (se informado) e à vista adiado em
/// <c>DelayMonths</c> meses. Nada é gravado; qualquer papel pode simular.
/// </summary>
[RequiresPermission(Permission.SimulationsRun)]
public sealed record GetPurchaseSimulationQuery(
    string Description,
    decimal Amount,
    Guid? CategoryId = null,
    Guid? CreditCardId = null,
    int Installments = 1,
    DateOnly? PurchaseDate = null,
    int DelayMonths = 3) : IQuery<Result<PurchaseSimulationView>>;

public sealed record PurchaseSimulationView(
    DateOnly AsOf,
    string Description,
    decimal Amount,
    DateOnly HorizonEnd,
    PurchaseSimulationResult Result,
    IReadOnlyList<string> Assumptions,
    string EngineVersion);

public sealed class GetPurchaseSimulationValidator : AbstractValidator<GetPurchaseSimulationQuery>
{
    public GetPurchaseSimulationValidator()
    {
        RuleFor(x => x.Description).NotEmpty().WithMessage("Diga o que pretende comprar.").MaximumLength(80);
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Informe o valor da compra.").LessThanOrEqualTo(999_999_999m);
        RuleFor(x => x.Installments).InclusiveBetween(1, 24).WithMessage("Parcelas de 1 a 24.");
        RuleFor(x => x.DelayMonths).InclusiveBetween(1, 12).WithMessage("Adiar de 1 a 12 meses.");
    }
}

public sealed class PurchaseSimulationHandler(
    IAppDbContext db,
    ITenantContext tenant,
    CashFlowInputBuilder cashFlow,
    HealthInputBuilder health,
    BudgetCalculator budgets,
    WorkspaceClock workspaceClock) : IQueryHandler<GetPurchaseSimulationQuery, Result<PurchaseSimulationView>>
{
    public const int HorizonMonths = 12;
    private static readonly PurchaseSimulator Simulator = new();
    private static readonly InstallmentEngine Installments = new();
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public async Task<Result<PurchaseSimulationView>> Handle(GetPurchaseSimulationQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var date = query.PurchaseDate is { } d && d > today ? d : today;
        if (date > today.AddMonths(12))
        {
            return Error.Validation("Simulation.DateTooFar", "Simule compras para os próximos 12 meses.");
        }
        var amount = Math.Round(query.Amount, 2, MidpointRounding.AwayFromZero);
        var description = TextNormalizer.CollapseSpaces(query.Description);

        CreditCard? card = null;
        if (query.CreditCardId is { } cardId)
        {
            card = await db.Set<CreditCard>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == cardId && c.Status == CreditCardStatus.Active, cancellationToken);
            if (card is null)
            {
                return CreditCardErrors.NotFound;
            }
        }

        var later = date.AddMonths(query.DelayMonths);
        var scenarios = new List<PurchaseScenario>
        {
            Cash("now", $"À vista em {date.ToString("dd/MM", PtBr)}", date, amount),
        };
        if (card is not null)
        {
            var lines = Installments.Calculate(new InstallmentInput(tenant.WorkspaceId, today, Money.DefaultCurrency, amount, query.Installments, date, Card: card.Cycle)).Value;
            scenarios.Add(new PurchaseScenario(
                "card",
                query.Installments == 1 ? $"No cartão {card.Name} (1x)" : $"{query.Installments}x no cartão {card.Name}",
                PurchasePaymentKind.CreditCard,
                [.. lines.Select(l => new PurchasePayment(l.DueDate, new DateOnly(l.CompetenceDate.Year, l.CompetenceDate.Month, 1), l.Amount))]));
        }

        scenarios.Add(Cash("later", $"À vista daqui a {(query.DelayMonths == 1 ? "1 mês" : $"{query.DelayMonths} meses")}", later, amount));

        var lastPayment = scenarios.SelectMany(s => s.Payments).Max(p => p.CashDate);
        var horizon = today.AddMonths(HorizonMonths);
        horizon = lastPayment.AddMonths(1) > horizon ? lastPayment.AddMonths(1) : horizon;
        var maxHorizon = today.AddDays(FinancialApp.Domain.Engines.CashFlow.CashFlowEngine.MaxHorizonDays);
        horizon = horizon > maxHorizon ? maxHorizon : horizon;
        var (baseInput, _) = await cashFlow.BuildAsync(tenant.WorkspaceId, today, horizon, cancellationToken);

        var healthInput = await health.BuildAsync(today, cancellationToken);
        var recent = healthInput.ClosedMonths.OrderByDescending(m => m.Month).Take(3).ToList();
        var income = recent.Count == 0 ? healthInput.CurrentMonthInflows : recent.Average(m => m.Income);
        var surplus = recent.Count == 0 ? healthInput.CurrentMonthInflows - healthInput.CurrentMonthOutflows : recent.Average(m => m.Income - m.Expenses);

        var input = new PurchaseSimulationInput(
            tenant.WorkspaceId,
            today,
            Money.DefaultCurrency,
            description,
            baseInput,
            scenarios,
            Math.Round(income, 2, MidpointRounding.AwayFromZero),
            healthInput.DebtServiceMonthly,
            Math.Round(surplus, 2, MidpointRounding.AwayFromZero),
            await PlannedCommitmentsAsync(cancellationToken),
            query.CategoryId is { } categoryId ? await CategoryBudgetAsync(categoryId, scenarios, today, cancellationToken) : []);
        var result = Simulator.Calculate(input);

        return new PurchaseSimulationView(
            today,
            description,
            amount,
            baseInput.HorizonEnd,
            result.Value,
            [.. result.Assumptions.Select(a => a.Description)],
            result.Version.ToString());
    }

    private static PurchaseScenario Cash(string key, string label, DateOnly date, decimal amount) =>
        new(key, label, PurchasePaymentKind.Cash, [new PurchasePayment(date, new DateOnly(date.Year, date.Month, 1), amount)]);

    /// <summary>Aportes mensais planejados nas metas ativas + o extra do plano de dívidas ativo (valor do plano − parcelas).</summary>
    private async Task<decimal> PlannedCommitmentsAsync(CancellationToken cancellationToken)
    {
        var goals = await db.Set<Goal>().AsNoTracking()
            .Where(g => g.Status == GoalStatus.Active && g.PlannedMonthlyContribution != null)
            .SumAsync(g => g.PlannedMonthlyContribution!.Value, cancellationToken);
        var plan = await db.Set<DebtPlan>().AsNoTracking().Where(p => p.IsActive).Select(p => new { p.MonthlyBudget, p.DebtIds }).FirstOrDefaultAsync(cancellationToken);
        if (plan is null)
        {
            return goals;
        }

        var minimums = (await db.Set<Debt>().AsNoTracking().Where(d => plan.DebtIds.Contains(d.Id) && d.Status == DebtStatus.Active).ToListAsync(cancellationToken)).Sum(d => d.MonthlyPayment);
        return goals + Math.Max(0m, plan.MonthlyBudget - minimums);
    }

    /// <summary>Planejado e realizado da categoria (ou da categoria-mãe orçada) em cada mês de competência dos cenários.</summary>
    private async Task<IReadOnlyList<CategoryBudgetMonth>> CategoryBudgetAsync(Guid categoryId, IReadOnlyList<PurchaseScenario> scenarios, DateOnly today, CancellationToken cancellationToken)
    {
        var category = await db.Set<Category>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == categoryId, cancellationToken);
        if (category is null)
        {
            return [];
        }

        var months = scenarios.SelectMany(s => s.Payments).Select(p => p.CompetenceMonth).Distinct().ToList();
        var monthBudgets = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).Where(b => months.Contains(b.Month)).ToListAsync(cancellationToken);
        if (monthBudgets.Count == 0)
        {
            return [];
        }

        var budgetable = await budgets.BudgetableCategoriesAsync(cancellationToken);
        var result = new List<CategoryBudgetMonth>();
        foreach (var budget in monthBudgets)
        {
            var items = (await budgets.CalculateAsync(budget, budgetable, today, cancellationToken)).Value.Items;
            var item = items.FirstOrDefault(i => i.CategoryId == categoryId) ?? items.FirstOrDefault(i => i.CategoryId == category.ParentId);
            if (item is not null)
            {
                result.Add(new CategoryBudgetMonth(budget.Month, item.Planned, item.Actual));
            }
        }

        return result;
    }
}
