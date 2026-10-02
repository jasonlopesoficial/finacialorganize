using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Recurring;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record RecurringSplitRequest(DateOnly FromDate, string Description, decimal Amount, Guid CategoryId, Guid? AccountId, Guid? CreditCardId, bool? IsEstimatedAmount);

public sealed record RecurringEndRequest(DateOnly EndDate);

public sealed record RecurringSkipRequest(DateOnly OccurrenceDate);

/// <summary>
/// <c>/workspaces/{workspaceId}/recurring-transactions</c> (docs/10-api-design.md §8.8). <c>PUT</c> = "todas"
/// (BR-REC-008); <c>POST …/split</c> = "esta e as seguintes" (BR-REC-007).
/// </summary>
public static class RecurringEndpoints
{
    public static RouteGroupBuilder MapRecurringEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}/recurring-transactions").RequireAuthorization().WithTags("Recurring");

        group.MapGet("/", async (bool? includeEnded, IQueryHandler<GetRecurringsQuery, Result<RecurringOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetRecurringsQuery(includeEnded ?? false), ct)).ToHttpResult())
            .WithName("ListRecurring");

        group.MapPost("/", async (Guid workspaceId, RecurringFields body, ICommandHandler<CreateRecurringCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateRecurringCommand(body), ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/recurring-transactions/{id}", new CreatedResponse(id))))
            .WithName("CreateRecurring");

        group.MapPut("/{recurringId:guid}", async (Guid recurringId, RecurringFields body, ICommandHandler<UpdateRecurringCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateRecurringCommand(recurringId, body), ct)).ToHttpResult())
            .WithName("UpdateRecurring");

        group.MapPost("/{recurringId:guid}/split", async (Guid recurringId, RecurringSplitRequest body, ICommandHandler<UpdateRecurringFromCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateRecurringFromCommand(recurringId, body.FromDate, body.Description, body.Amount, body.CategoryId, body.AccountId, body.CreditCardId, body.IsEstimatedAmount ?? false), ct)).ToHttpResult(id => TypedResults.Ok(new CreatedResponse(id))))
            .WithName("SplitRecurring");

        group.MapPost("/{recurringId:guid}/pause", async (Guid recurringId, ICommandHandler<PauseRecurringCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new PauseRecurringCommand(recurringId), ct)).ToHttpResult())
            .WithName("PauseRecurring");

        group.MapPost("/{recurringId:guid}/resume", async (Guid recurringId, ICommandHandler<ResumeRecurringCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new ResumeRecurringCommand(recurringId), ct)).ToHttpResult())
            .WithName("ResumeRecurring");

        group.MapPost("/{recurringId:guid}/end", async (Guid recurringId, RecurringEndRequest body, ICommandHandler<EndRecurringCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new EndRecurringCommand(recurringId, body.EndDate), ct)).ToHttpResult())
            .WithName("EndRecurring");

        group.MapPost("/{recurringId:guid}/skip", async (Guid recurringId, RecurringSkipRequest body, ICommandHandler<SkipOccurrenceCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new SkipOccurrenceCommand(recurringId, body.OccurrenceDate), ct)).ToHttpResult())
            .WithName("SkipRecurringOccurrence");

        group.MapDelete("/{recurringId:guid}", async (Guid recurringId, ICommandHandler<DeleteRecurringCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteRecurringCommand(recurringId), ct)).ToHttpResult())
            .WithName("DeleteRecurring");

        return v1;
    }
}
