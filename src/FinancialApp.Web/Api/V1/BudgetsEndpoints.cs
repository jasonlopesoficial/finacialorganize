using System.Globalization;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Notifications;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record CreateBudgetRequest(BudgetStart Start);

public sealed record BudgetItemRequest(decimal Planned);

public sealed record CreatedItemsResponse(int Items);

/// <summary>
/// Orçamento mensal (<c>/workspaces/{id}/budgets/{yyyy-MM}</c>, docs/10 §8.9) e central de notificações do
/// usuário (<c>/me/notifications</c>, §8.15).
/// </summary>
public static class BudgetsEndpoints
{
    public static RouteGroupBuilder MapBudgetsEndpoints(this RouteGroupBuilder v1)
    {
        var budgets = v1.MapGroup("/workspaces/{workspaceId:guid}/budgets/{month}").RequireAuthorization().WithTags("Budgets");

        budgets.MapGet("/", async (string month, IQueryHandler<GetBudgetQuery, Result<BudgetView>> handler, CancellationToken ct) =>
                TryMonth(month, out var m) ? (await handler.Handle(new GetBudgetQuery(m), ct)).ToHttpResult() : InvalidMonth())
            .WithName("GetBudget");

        budgets.MapPost("/", async (string month, CreateBudgetRequest body, ICommandHandler<CreateBudgetCommand, Result<int>> handler, CancellationToken ct) =>
                TryMonth(month, out var m) ? (await handler.Handle(new CreateBudgetCommand(m, body.Start), ct)).ToHttpResult(n => TypedResults.Ok(new CreatedItemsResponse(n))) : InvalidMonth())
            .WithName("CreateBudget");

        budgets.MapPut("/items/{categoryId:guid}", async (string month, Guid categoryId, BudgetItemRequest body, ICommandHandler<SetBudgetItemCommand, Result> handler, CancellationToken ct) =>
                TryMonth(month, out var m) ? (await handler.Handle(new SetBudgetItemCommand(m, categoryId, body.Planned), ct)).ToHttpResult() : InvalidMonth())
            .WithName("SetBudgetItem");

        budgets.MapDelete("/items/{categoryId:guid}", async (string month, Guid categoryId, ICommandHandler<RemoveBudgetItemCommand, Result> handler, CancellationToken ct) =>
                TryMonth(month, out var m) ? (await handler.Handle(new RemoveBudgetItemCommand(m, categoryId), ct)).ToHttpResult() : InvalidMonth())
            .WithName("RemoveBudgetItem");

        budgets.MapDelete("/", async (string month, ICommandHandler<DeleteBudgetCommand, Result> handler, CancellationToken ct) =>
                TryMonth(month, out var m) ? (await handler.Handle(new DeleteBudgetCommand(m), ct)).ToHttpResult() : InvalidMonth())
            .WithName("DeleteBudget");

        var notifications = v1.MapGroup("/me/notifications").RequireAuthorization().WithTags("Me");
        notifications.MapGet("/", async (int? take, IQueryHandler<GetMyNotificationsQuery, Result<NotificationsOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetMyNotificationsQuery(take ?? 20), ct)).ToHttpResult())
            .WithName("ListMyNotifications");
        notifications.MapPost("/{notificationId:guid}/read", async (Guid notificationId, ICommandHandler<MarkNotificationReadCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new MarkNotificationReadCommand(notificationId), ct)).ToHttpResult())
            .WithName("MarkNotificationRead");
        notifications.MapPost("/read-all", async (ICommandHandler<MarkAllNotificationsReadCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new MarkAllNotificationsReadCommand(), ct)).ToHttpResult())
            .WithName("MarkAllNotificationsRead");

        return v1;
    }

    private static bool TryMonth(string value, out DateOnly month) =>
        DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);

    private static IResult InvalidMonth() => Error.Validation("Budget.InvalidMonth", "Mês no formato yyyy-MM.").ToProblem();
}
