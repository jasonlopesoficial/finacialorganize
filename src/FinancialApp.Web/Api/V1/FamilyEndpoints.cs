using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Family;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record SettlementRequest(Guid FromMemberId, Guid ToMemberId, decimal Amount, DateOnly Date, string? Notes);

/// <summary>
/// Família avançada (T-303), só em espaço familiar com a flag <c>FamilySharing</c>: visão por membro e saldo do rateio
/// (<c>GET /family?month=</c>), rateio de uma despesa (<c>PUT /transactions/{id}/shares</c>) e acertos.
/// </summary>
public static class FamilyEndpoints
{
    public static RouteGroupBuilder MapFamilyEndpoints(this RouteGroupBuilder v1)
    {
        var workspace = v1.MapGroup("/workspaces/{workspaceId:guid}").RequireAuthorization().WithTags("Family");

        workspace.MapGet("/family", async (DateOnly? month, IQueryHandler<GetFamilyOverviewQuery, Result<FamilyOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetFamilyOverviewQuery(month), ct)).ToHttpResult())
            .WithName("GetFamilyOverview");

        workspace.MapPut("/transactions/{transactionId:guid}/shares", async (Guid transactionId, IReadOnlyList<SharePart> parts, ICommandHandler<SetTransactionSharesCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new SetTransactionSharesCommand(transactionId, parts), ct)).ToHttpResult())
            .WithName("SetTransactionShares");

        workspace.MapPost("/family/settlements", async (Guid workspaceId, SettlementRequest body, ICommandHandler<RecordSettlementCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new RecordSettlementCommand(body.FromMemberId, body.ToMemberId, body.Amount, body.Date, body.Notes), ct))
                    .ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/family", new CreatedResponse(id))))
            .WithName("RecordSettlement");

        workspace.MapDelete("/family/settlements/{settlementId:guid}", async (Guid settlementId, ICommandHandler<DeleteSettlementCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteSettlementCommand(settlementId), ct)).ToHttpResult())
            .WithName("DeleteSettlement");

        return v1;
    }
}
