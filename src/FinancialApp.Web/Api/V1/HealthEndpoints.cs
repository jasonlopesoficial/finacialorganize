using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Health;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

/// <summary>Saúde financeira (FIN-070, FIN-071): indicadores atuais e evolução pelos fechamentos mensais.</summary>
public static class HealthEndpoints
{
    public static RouteGroupBuilder MapHealthEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/workspaces/{workspaceId:guid}/financial-health", async (IQueryHandler<GetFinancialHealthQuery, Result<FinancialHealthView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetFinancialHealthQuery(), ct)).ToHttpResult())
            .RequireAuthorization()
            .WithTags("FinancialHealth")
            .WithName("GetFinancialHealth");
        return v1;
    }
}
