using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Recovery;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record RecoveryModeRequest(bool Hidden);

/// <summary>Plano de Recuperação Financeira (FIN-063) e o destaque no painel (FIN-114).</summary>
public static class RecoveryEndpoints
{
    public static RouteGroupBuilder MapRecoveryEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}/recovery-plan").RequireAuthorization().WithTags("Recovery");

        group.MapGet("/", async (IQueryHandler<GetRecoveryPlanQuery, Result<RecoveryPlanView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetRecoveryPlanQuery(), ct)).ToHttpResult())
            .WithName("GetRecoveryPlan");

        group.MapPut("/dashboard", async (RecoveryModeRequest body, ICommandHandler<SetRecoveryModeHiddenCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new SetRecoveryModeHiddenCommand(body.Hidden), ct)).ToHttpResult())
            .WithName("SetRecoveryModeHidden");

        return v1;
    }
}
