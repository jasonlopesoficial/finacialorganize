using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record AccountRequest(
    string Name,
    AccountType Type,
    decimal InitialBalance,
    DateOnly? InitialBalanceDate,
    bool? IncludeInTotal,
    string? Color,
    string? Icon);

public sealed record CreatedResponse(Guid Id);

/// <summary>
/// <c>/api/v1/workspaces/{workspaceId}/accounts</c> (docs/10-api-design.md §8.4). O workspace da rota é validado
/// pelo <c>TenantResolutionMiddleware</c> (não membro → 404); papel e assinatura são verificados nos handlers.
/// </summary>
public static class AccountsEndpoints
{
    public static RouteGroupBuilder MapAccountsEndpoints(this RouteGroupBuilder v1)
    {
        var accounts = v1.MapGroup("/workspaces/{workspaceId:guid}/accounts")
            .RequireAuthorization()
            .WithTags("Accounts");

        accounts.MapGet("/", async (bool? includeArchived, IQueryHandler<GetAccountsQuery, Result<AccountsOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetAccountsQuery(includeArchived ?? false), ct)).ToHttpResult())
            .WithName("ListAccounts");

        accounts.MapGet("/{accountId:guid}", async (Guid accountId, IQueryHandler<GetAccountQuery, Result<AccountView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetAccountQuery(accountId), ct)).ToHttpResult())
            .WithName("GetAccount");

        accounts.MapPost("/", async (Guid workspaceId, AccountRequest body, ICommandHandler<CreateAccountCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateAccountCommand(body.Name, body.Type, body.InitialBalance, body.InitialBalanceDate, body.IncludeInTotal, body.Color, body.Icon), ct))
                    .ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/accounts/{id}", new CreatedResponse(id))))
            .WithName("CreateAccount");

        accounts.MapPut("/{accountId:guid}", async (Guid accountId, AccountRequest body, ICommandHandler<UpdateAccountCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateAccountCommand(accountId, body.Name, body.Type, body.InitialBalance, body.InitialBalanceDate, body.IncludeInTotal, body.Color, body.Icon), ct)).ToHttpResult())
            .WithName("UpdateAccount");

        accounts.MapPost("/{accountId:guid}/archive", async (Guid accountId, ICommandHandler<ArchiveAccountCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new ArchiveAccountCommand(accountId), ct)).ToHttpResult())
            .WithName("ArchiveAccount");

        accounts.MapPost("/{accountId:guid}/unarchive", async (Guid accountId, ICommandHandler<UnarchiveAccountCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UnarchiveAccountCommand(accountId), ct)).ToHttpResult())
            .WithName("UnarchiveAccount");

        accounts.MapDelete("/{accountId:guid}", async (Guid accountId, ICommandHandler<DeleteAccountCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteAccountCommand(accountId), ct)).ToHttpResult())
            .WithName("DeleteAccount");

        return v1;
    }
}
