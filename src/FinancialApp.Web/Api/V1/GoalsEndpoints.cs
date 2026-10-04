using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Goals;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Goals;

namespace FinancialApp.Web.Api.V1;

public sealed record GoalStatusRequest(GoalStatus Status);

public sealed record GoalContributionRequest(DateOnly Date, decimal Amount, GoalContributionKind? Kind, string? Notes);

/// <summary><c>/workspaces/{workspaceId}/goals</c> (FIN-068, FIN-069): inclui contribuição necessária e previsão (BR-GOAL-003/004).</summary>
public static class GoalsEndpoints
{
    public static RouteGroupBuilder MapGoalsEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}/goals").RequireAuthorization().WithTags("Goals");

        group.MapGet("/", async (IQueryHandler<GetGoalsQuery, Result<GoalsOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetGoalsQuery(), ct)).ToHttpResult())
            .WithName("ListGoals");

        group.MapGet("/{goalId:guid}", async (Guid goalId, IQueryHandler<GetGoalQuery, Result<GoalDetail>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetGoalQuery(goalId), ct)).ToHttpResult())
            .WithName("GetGoal");

        group.MapPost("/", async (Guid workspaceId, GoalFields body, ICommandHandler<CreateGoalCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateGoalCommand(body), ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/goals/{id}", new CreatedResponse(id))))
            .WithName("CreateGoal");

        group.MapPut("/{goalId:guid}", async (Guid goalId, GoalFields body, ICommandHandler<UpdateGoalCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateGoalCommand(goalId, body), ct)).ToHttpResult())
            .WithName("UpdateGoal");

        group.MapPost("/{goalId:guid}/status", async (Guid goalId, GoalStatusRequest body, ICommandHandler<ChangeGoalStatusCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new ChangeGoalStatusCommand(goalId, body.Status), ct)).ToHttpResult())
            .WithName("ChangeGoalStatus");

        group.MapDelete("/{goalId:guid}", async (Guid goalId, ICommandHandler<DeleteGoalCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteGoalCommand(goalId), ct)).ToHttpResult())
            .WithName("DeleteGoal");

        group.MapPost("/{goalId:guid}/contributions", async (Guid workspaceId, Guid goalId, GoalContributionRequest body, ICommandHandler<AddGoalContributionCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new AddGoalContributionCommand(goalId, body.Date, body.Amount, body.Kind ?? GoalContributionKind.Deposit, body.Notes), ct)).ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/goals/{goalId}", new CreatedResponse(id))))
            .WithName("AddGoalContribution");

        group.MapDelete("/{goalId:guid}/contributions/{contributionId:guid}", async (Guid goalId, Guid contributionId, ICommandHandler<DeleteGoalContributionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteGoalContributionCommand(goalId, contributionId), ct)).ToHttpResult())
            .WithName("DeleteGoalContribution");

        return v1;
    }
}
