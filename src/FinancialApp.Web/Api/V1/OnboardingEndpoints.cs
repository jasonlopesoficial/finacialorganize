using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Onboarding;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Onboarding;

namespace FinancialApp.Web.Api.V1;

public sealed record OnboardingStepRequest(OnboardingStep Step);

/// <summary>
/// <c>/workspaces/{workspaceId}/onboarding</c> (FIN-094) e <c>/diagnosis</c> (FIN-096). O diagnóstico é educacional,
/// baseado em dados declarados e registrados; não é recomendação.
/// </summary>
public static class OnboardingEndpoints
{
    public static RouteGroupBuilder MapOnboardingEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}").RequireAuthorization().WithTags("Onboarding");

        group.MapGet("/onboarding", async (IQueryHandler<GetOnboardingQuery, Result<OnboardingView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetOnboardingQuery(), ct)).ToHttpResult())
            .WithName("GetOnboarding");

        group.MapPost("/onboarding/income", async (SaveIncomeStepCommand body, ICommandHandler<SaveIncomeStepCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .WithName("SaveOnboardingIncome");

        group.MapPost("/onboarding/expenses", async (SaveExpensesStepCommand body, ICommandHandler<SaveExpensesStepCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .WithName("SaveOnboardingExpenses");

        group.MapPost("/onboarding/cards", async (SaveCardsStepCommand body, ICommandHandler<SaveCardsStepCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .WithName("SaveOnboardingCards");

        group.MapPost("/onboarding/reserve", async (SaveReserveStepCommand body, ICommandHandler<SaveReserveStepCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .WithName("SaveOnboardingReserve");

        group.MapPost("/onboarding/advance", async (OnboardingStepRequest body, ICommandHandler<AdvanceOnboardingCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new AdvanceOnboardingCommand(body.Step), ct)).ToHttpResult())
            .WithName("AdvanceOnboarding");

        group.MapPost("/onboarding/go-to", async (OnboardingStepRequest body, ICommandHandler<GoToOnboardingStepCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new GoToOnboardingStepCommand(body.Step), ct)).ToHttpResult())
            .WithName("GoToOnboardingStep");

        group.MapPost("/onboarding/finish", async (ICommandHandler<FinishOnboardingCommand, Result<DiagnosisView>> handler, CancellationToken ct) =>
                (await handler.Handle(new FinishOnboardingCommand(), ct)).ToHttpResult(TypedResults.Ok))
            .WithName("FinishOnboarding");

        group.MapGet("/diagnosis", async (Guid? snapshotId, IQueryHandler<GetDiagnosisQuery, Result<DiagnosisView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDiagnosisQuery(snapshotId), ct)).ToHttpResult())
            .WithName("GetDiagnosis");

        group.MapGet("/diagnosis/history", async (IQueryHandler<GetDiagnosisHistoryQuery, Result<IReadOnlyList<DiagnosisHistoryItem>>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDiagnosisHistoryQuery(), ct)).ToHttpResult())
            .WithName("GetDiagnosisHistory");

        group.MapPost("/diagnosis/refresh", async (ICommandHandler<RefreshDiagnosisCommand, Result<DiagnosisView>> handler, CancellationToken ct) =>
                (await handler.Handle(new RefreshDiagnosisCommand(), ct)).ToHttpResult(TypedResults.Ok))
            .WithName("RefreshDiagnosis");

        return v1;
    }
}
