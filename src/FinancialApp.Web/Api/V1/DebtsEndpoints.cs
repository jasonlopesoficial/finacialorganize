using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Debts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;

namespace FinancialApp.Web.Api.V1;

public sealed record CreateDebtRequest(DebtFields Fields, decimal CurrentBalance, DateOnly? BalanceReferenceDate);

public sealed record DebtBalanceRequest(decimal Balance, DateOnly? ReferenceDate);

public sealed record DebtDelinquencyRequest(DateOnly? DelinquentSince);

public sealed record DebtPaymentRequest(DateOnly Date, decimal Amount, decimal? Principal, decimal? Interest, DebtPaymentKind? Kind, Guid? AccountId, Guid? CategoryId);

/// <summary>
/// <c>/workspaces/{workspaceId}/debts</c> (FIN-053..058). <c>GET …/debts/plan</c> compara as estratégias de quitação:
/// simulação educacional, não recomendação nem promessa.
/// </summary>
public static class DebtsEndpoints
{
    public static RouteGroupBuilder MapDebtsEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}/debts").RequireAuthorization().WithTags("Debts");

        group.MapGet("/", async (IQueryHandler<GetDebtsQuery, Result<DebtsOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDebtsQuery(), ct)).ToHttpResult())
            .WithName("ListDebts");

        group.MapGet("/plan", async (decimal? monthlyBudget, decimal? extraMonthly, DateOnly? lumpSumMonth, decimal? lumpSumAmount, Guid[]? customOrder, IQueryHandler<GetDebtPlanQuery, Result<DebtPlanView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDebtPlanQuery(monthlyBudget, extraMonthly ?? 0m, lumpSumMonth, lumpSumAmount, customOrder), ct)).ToHttpResult())
            .WithName("CompareDebtStrategies");

        group.MapGet("/plan/saved", async (IQueryHandler<GetDebtPlanTrackingQuery, Result<DebtPlanTrackingView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDebtPlanTrackingQuery(), ct)).ToHttpResult())
            .WithName("GetSavedDebtPlan");

        group.MapPut("/plan/saved", async (SaveDebtPlanCommand body, ICommandHandler<SaveDebtPlanCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .WithName("SaveDebtPlan");

        group.MapDelete("/plan/saved", async (ICommandHandler<DeleteDebtPlanCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteDebtPlanCommand(), ct)).ToHttpResult())
            .WithName("DeleteDebtPlan");

        group.MapGet("/{debtId:guid}", async (Guid debtId, IQueryHandler<GetDebtQuery, Result<DebtDetail>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDebtQuery(debtId), ct)).ToHttpResult())
            .WithName("GetDebt");

        group.MapPost("/", async (Guid workspaceId, CreateDebtRequest body, ICommandHandler<CreateDebtCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateDebtCommand(body.Fields, body.CurrentBalance, body.BalanceReferenceDate), ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/debts/{id}", new CreatedResponse(id))))
            .WithName("CreateDebt");

        group.MapPut("/{debtId:guid}", async (Guid debtId, DebtFields body, ICommandHandler<UpdateDebtCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateDebtCommand(debtId, body), ct)).ToHttpResult())
            .WithName("UpdateDebt");

        group.MapPost("/{debtId:guid}/balance", async (Guid debtId, DebtBalanceRequest body, ICommandHandler<UpdateDebtBalanceCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateDebtBalanceCommand(debtId, body.Balance, body.ReferenceDate), ct)).ToHttpResult())
            .WithName("UpdateDebtBalance");

        group.MapPost("/{debtId:guid}/delinquency", async (Guid debtId, DebtDelinquencyRequest body, ICommandHandler<SetDebtDelinquencyCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new SetDebtDelinquencyCommand(debtId, body.DelinquentSince), ct)).ToHttpResult())
            .WithName("SetDebtDelinquency");

        group.MapPost("/{debtId:guid}/payments", async (Guid workspaceId, Guid debtId, DebtPaymentRequest body, ICommandHandler<RegisterDebtPaymentCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new RegisterDebtPaymentCommand(debtId, body.Date, body.Amount, body.Principal, body.Interest, body.Kind ?? DebtPaymentKind.Regular, body.AccountId, body.CategoryId), ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/debts/{debtId}", new CreatedResponse(id))))
            .WithName("RegisterDebtPayment");

        group.MapDelete("/{debtId:guid}/payments/{paymentId:guid}", async (Guid debtId, Guid paymentId, ICommandHandler<DeleteDebtPaymentCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteDebtPaymentCommand(debtId, paymentId), ct)).ToHttpResult())
            .WithName("DeleteDebtPayment");

        group.MapDelete("/{debtId:guid}", async (Guid debtId, ICommandHandler<DeleteDebtCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteDebtCommand(debtId), ct)).ToHttpResult())
            .WithName("DeleteDebt");

        return v1;
    }
}
