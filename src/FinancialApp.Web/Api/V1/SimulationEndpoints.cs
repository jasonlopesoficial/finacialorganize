using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Simulation;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

/// <summary>"Posso comprar?" (FIN-107/108): <c>POST …/simulations/purchase</c> calcula sem gravar nada.</summary>
public static class SimulationEndpoints
{
    public static RouteGroupBuilder MapSimulationEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/workspaces/{workspaceId:guid}/simulations/purchase", async (GetPurchaseSimulationQuery body, IQueryHandler<GetPurchaseSimulationQuery, Result<PurchaseSimulationView>> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .RequireAuthorization()
            .WithTags("Simulations")
            .WithName("SimulatePurchase");
        return v1;
    }
}
