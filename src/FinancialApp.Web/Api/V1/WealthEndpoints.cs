using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Wealth;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Wealth;

namespace FinancialApp.Web.Api.V1;

public sealed record UpdateAssetRequest(string Name, AssetType Type, string? Notes, WealthItemStatus? Status);

public sealed record RevalueAssetRequest(decimal Value, DateOnly? ValuationDate);

public sealed record LiabilityRequest(string Name, decimal Balance, DateOnly? ReferenceDate, string? Notes);

/// <summary>Reserva de emergência (FIN-109) e patrimônio (FIN-110/111): <c>/emergency-fund</c>, <c>/net-worth</c>, <c>/assets</c>, <c>/liabilities</c>.</summary>
public static class WealthEndpoints
{
    public static RouteGroupBuilder MapWealthEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}").RequireAuthorization().WithTags("Wealth");

        group.MapGet("/emergency-fund", async (IQueryHandler<GetEmergencyFundQuery, Result<EmergencyFundView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetEmergencyFundQuery(), ct)).ToHttpResult())
            .WithName("GetEmergencyFund");

        group.MapPut("/emergency-fund", async (ConfigureEmergencyFundCommand body, ICommandHandler<ConfigureEmergencyFundCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult())
            .WithName("ConfigureEmergencyFund");

        group.MapGet("/net-worth", async (IQueryHandler<GetNetWorthQuery, Result<NetWorthView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetNetWorthQuery(), ct)).ToHttpResult())
            .WithName("GetNetWorth");

        group.MapPost("/assets", async (Guid workspaceId, CreateAssetCommand body, ICommandHandler<CreateAssetCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(body, ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/net-worth", new CreatedResponse(id))))
            .WithName("CreateAsset");

        group.MapPut("/assets/{assetId:guid}", async (Guid assetId, UpdateAssetRequest body, ICommandHandler<UpdateAssetCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateAssetCommand(assetId, body.Name, body.Type, body.Notes, body.Status ?? WealthItemStatus.Active), ct)).ToHttpResult())
            .WithName("UpdateAsset");

        group.MapPost("/assets/{assetId:guid}/valuations", async (Guid assetId, RevalueAssetRequest body, ICommandHandler<RevalueAssetCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new RevalueAssetCommand(assetId, body.Value, body.ValuationDate), ct)).ToHttpResult())
            .WithName("RevalueAsset");

        group.MapDelete("/assets/{assetId:guid}", async (Guid assetId, ICommandHandler<DeleteAssetCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteAssetCommand(assetId), ct)).ToHttpResult())
            .WithName("DeleteAsset");

        group.MapPost("/liabilities", async (Guid workspaceId, LiabilityRequest body, ICommandHandler<SaveLiabilityCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new SaveLiabilityCommand(null, body.Name, body.Balance, body.ReferenceDate, body.Notes), ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/net-worth", new CreatedResponse(id))))
            .WithName("CreateLiability");

        group.MapPut("/liabilities/{liabilityId:guid}", async (Guid liabilityId, LiabilityRequest body, ICommandHandler<SaveLiabilityCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new SaveLiabilityCommand(liabilityId, body.Name, body.Balance, body.ReferenceDate, body.Notes), ct)).ToHttpResult())
            .WithName("UpdateLiability");

        group.MapDelete("/liabilities/{liabilityId:guid}", async (Guid liabilityId, ICommandHandler<DeleteLiabilityCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteLiabilityCommand(liabilityId), ct)).ToHttpResult())
            .WithName("DeleteLiability");

        return v1;
    }
}
