using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record CreateCategoryRequest(string Name, CategoryKind Kind, ExpenseClass? ExpenseClass, Guid? ParentId, string? Color, string? Icon);

public sealed record UpdateCategoryRequest(string Name, ExpenseClass? ExpenseClass, string? Color, string? Icon);

public sealed record RestoredResponse(int Created);

public sealed record ArchiveCategoryRequest(Guid? MoveToCategoryId);

public sealed record ArchivedResponse(int MovedTransactions);

/// <summary><c>/api/v1/workspaces/{workspaceId}/categories</c> (docs/10-api-design.md §8.6). Mesclar = arquivar com <c>moveToCategoryId</c>.</summary>
public static class CategoriesEndpoints
{
    public static RouteGroupBuilder MapCategoriesEndpoints(this RouteGroupBuilder v1)
    {
        var categories = v1.MapGroup("/workspaces/{workspaceId:guid}/categories")
            .RequireAuthorization()
            .WithTags("Categories");

        categories.MapGet("/", async (bool? includeArchived, IQueryHandler<GetCategoriesQuery, Result<CategoriesOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetCategoriesQuery(includeArchived ?? false), ct)).ToHttpResult())
            .WithName("ListCategories");

        categories.MapPost("/", async (Guid workspaceId, CreateCategoryRequest body, ICommandHandler<CreateCategoryCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateCategoryCommand(body.Name, body.Kind, body.ExpenseClass, body.ParentId, body.Color, body.Icon), ct))
                    .ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/categories/{id}", new CreatedResponse(id))))
            .WithName("CreateCategory");

        categories.MapPut("/{categoryId:guid}", async (Guid categoryId, UpdateCategoryRequest body, ICommandHandler<UpdateCategoryCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateCategoryCommand(categoryId, body.Name, body.ExpenseClass, body.Color, body.Icon), ct)).ToHttpResult())
            .WithName("UpdateCategory");

        categories.MapPost("/{categoryId:guid}/archive", async (Guid categoryId, ArchiveCategoryRequest? body, ICommandHandler<ArchiveCategoryCommand, Result<int>> handler, CancellationToken ct) =>
                (await handler.Handle(new ArchiveCategoryCommand(categoryId, body?.MoveToCategoryId), ct)).ToHttpResult(n => TypedResults.Ok(new ArchivedResponse(n))))
            .WithName("ArchiveCategory");

        categories.MapPost("/{categoryId:guid}/unarchive", async (Guid categoryId, ICommandHandler<UnarchiveCategoryCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UnarchiveCategoryCommand(categoryId), ct)).ToHttpResult())
            .WithName("UnarchiveCategory");

        categories.MapPost("/restore-defaults", async (ICommandHandler<RestoreDefaultCategoriesCommand, Result<int>> handler, CancellationToken ct) =>
                (await handler.Handle(new RestoreDefaultCategoriesCommand(), ct)).ToHttpResult(n => TypedResults.Ok(new RestoredResponse(n))))
            .WithName("RestoreDefaultCategories");

        return v1;
    }
}
