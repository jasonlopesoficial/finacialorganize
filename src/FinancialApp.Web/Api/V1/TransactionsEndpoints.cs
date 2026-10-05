using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Transactions;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;

namespace FinancialApp.Web.Api.V1;

public sealed record CreateTransactionRequest(
    TransactionType Type,
    string Description,
    decimal Amount,
    DateOnly Date,
    TransactionStatus Status,
    Guid AccountId,
    Guid CategoryId,
    DateOnly? CompetenceDate,
    Guid? ResponsibleMemberId,
    string? Notes,
    IReadOnlyList<string>? Tags);

public sealed record UpdateTransactionRequest(
    string Description,
    decimal Amount,
    DateOnly Date,
    Guid AccountId,
    Guid CategoryId,
    DateOnly? CompetenceDate,
    Guid? ResponsibleMemberId,
    string? Notes,
    IReadOnlyList<string>? Tags);

public sealed record PayRequest(DateOnly? PaidDate);

public sealed record TransferRequest(Guid FromAccountId, Guid ToAccountId, decimal Amount, DateOnly Date, TransactionStatus Status, string? Description, string? Notes);

public sealed record BalanceAdjustmentRequest(decimal ActualBalance);

/// <summary>
/// Lançamentos, transferências e etiquetas (docs/10-api-design.md §8.5). Status na criação: <c>Pending</c> ou
/// <c>Paid</c>. Mudanças de status pelas ações <c>pay</c>/<c>unpay</c>/<c>cancel</c>.
/// </summary>
public static class TransactionsEndpoints
{
    public static RouteGroupBuilder MapTransactionsEndpoints(this RouteGroupBuilder v1)
    {
        var workspace = v1.MapGroup("/workspaces/{workspaceId:guid}").RequireAuthorization();
        var transactions = workspace.MapGroup("/transactions").WithTags("Transactions");

        transactions.MapGet("/", async (
                DateOnly? from,
                DateOnly? to,
                TransactionView? view,
                TransactionStatusFilter? status,
                Guid? accountId,
                Guid? categoryId,
                Guid? tagId,
                string? q,
                int? page,
                int? pageSize,
                IQueryHandler<GetTransactionsQuery, Result<TransactionPage>> handler,
                CancellationToken ct) =>
                (await handler.Handle(new GetTransactionsQuery(from, to, view ?? TransactionView.All, status ?? TransactionStatusFilter.All, accountId, categoryId, tagId, q, page ?? 1, pageSize ?? 50), ct)).ToHttpResult())
            .WithName("ListTransactions");

        transactions.MapGet("/{transactionId:guid}", async (Guid transactionId, IQueryHandler<GetTransactionQuery, Result<TransactionListItem>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetTransactionQuery(transactionId), ct)).ToHttpResult())
            .WithName("GetTransaction");

        transactions.MapPost("/", async (Guid workspaceId, CreateTransactionRequest body, ICommandHandler<CreateTransactionCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                if (body.Status == TransactionStatus.Canceled)
                {
                    return TransactionErrors.InvalidStatus.ToProblem();
                }

                var command = new CreateTransactionCommand(body.Type, body.Description, body.Amount, body.Date, body.Status == TransactionStatus.Paid, body.AccountId, body.CategoryId, body.CompetenceDate, body.ResponsibleMemberId, body.Notes, body.Tags);
                return (await handler.Handle(command, ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/transactions/{id}", new CreatedResponse(id)));
            })
            .WithName("CreateTransaction");

        transactions.MapPut("/{transactionId:guid}", async (Guid transactionId, UpdateTransactionRequest body, ICommandHandler<UpdateTransactionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateTransactionCommand(transactionId, body.Description, body.Amount, body.Date, body.AccountId, body.CategoryId, body.CompetenceDate, body.ResponsibleMemberId, body.Notes, body.Tags), ct)).ToHttpResult())
            .WithName("UpdateTransaction");

        transactions.MapPut("/{transactionId:guid}/split", async (Guid transactionId, IReadOnlyList<SplitPart> parts, ICommandHandler<SplitTransactionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new SplitTransactionCommand(transactionId, parts), ct)).ToHttpResult())
            .WithName("SplitTransaction");

        transactions.MapDelete("/{transactionId:guid}", async (Guid transactionId, ICommandHandler<DeleteTransactionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteTransactionCommand(transactionId), ct)).ToHttpResult())
            .WithName("DeleteTransaction");

        transactions.MapPost("/{transactionId:guid}/pay", async (Guid transactionId, PayRequest? body, ICommandHandler<PayTransactionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new PayTransactionCommand(transactionId, body?.PaidDate), ct)).ToHttpResult())
            .WithName("PayTransaction");

        transactions.MapPost("/{transactionId:guid}/unpay", async (Guid transactionId, ICommandHandler<UnpayTransactionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UnpayTransactionCommand(transactionId), ct)).ToHttpResult())
            .WithName("UnpayTransaction");

        transactions.MapPost("/{transactionId:guid}/cancel", async (Guid transactionId, ICommandHandler<CancelTransactionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new CancelTransactionCommand(transactionId), ct)).ToHttpResult())
            .WithName("CancelTransaction");

        var transfers = workspace.MapGroup("/transfers").WithTags("Transactions");
        transfers.MapPost("/", async (TransferRequest body, ICommandHandler<CreateTransferCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                if (body.Status == TransactionStatus.Canceled)
                {
                    return TransactionErrors.InvalidStatus.ToProblem();
                }

                var command = new CreateTransferCommand(body.FromAccountId, body.ToAccountId, body.Amount, body.Date, body.Status == TransactionStatus.Paid, body.Description, body.Notes);
                return (await handler.Handle(command, ct)).ToHttpResult(id => TypedResults.Ok(new CreatedResponse(id)));
            })
            .WithName("CreateTransfer");

        transfers.MapPut("/{transferGroupId:guid}", async (Guid transferGroupId, TransferRequest body, ICommandHandler<UpdateTransferCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateTransferCommand(transferGroupId, body.FromAccountId, body.ToAccountId, body.Amount, body.Date, body.Description, body.Notes), ct)).ToHttpResult())
            .WithName("UpdateTransfer");

        workspace.MapPost("/accounts/{accountId:guid}/balance-adjustments", async (Guid accountId, BalanceAdjustmentRequest body, ICommandHandler<AdjustAccountBalanceCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new AdjustAccountBalanceCommand(accountId, body.ActualBalance), ct)).ToHttpResult(id => TypedResults.Ok(new CreatedResponse(id))))
            .WithTags("Accounts")
            .WithName("AdjustAccountBalance");

        var tags = workspace.MapGroup("/tags").WithTags("Tags");
        tags.MapGet("/", async (IQueryHandler<GetTagsQuery, Result<IReadOnlyList<TagView>>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetTagsQuery(), ct)).ToHttpResult())
            .WithName("ListTags");
        tags.MapDelete("/{tagId:guid}", async (Guid tagId, ICommandHandler<DeleteTagCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteTagCommand(tagId), ct)).ToHttpResult())
            .WithName("DeleteTag");

        return v1;
    }
}
