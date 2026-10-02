using System.Net;
using System.Net.Http.Json;
using FinancialApp.Application.Categories;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FinancialApp.IntegrationTests.Infrastructure.TestAccounts;

namespace FinancialApp.IntegrationTests.Categories;

public sealed class CategoryTests(PostgresFixture db) : IAsyncLifetime
{
    private readonly FinancialAppFactory _factory = new(db, configureServices: ActingAs.Enable);
    private ApplicationUser _owner = null!;
    private ApplicationUser _member = null!;
    private Workspace _family = null!;

    public async ValueTask InitializeAsync()
    {
        await db.ResetAsync();
        _owner = await CreateAsync(_factory, "dono@exemplo.com", withWorkspace: false);
        _member = await CreateAsync(_factory, "membro@exemplo.com", withWorkspace: false);
        _family = await TestWorkspaces.CreateAsync(db, _owner.Id, "Família", WorkspaceType.Family, (_member.Id, WorkspaceRole.Member));
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task New_workspace_gets_the_default_catalog_in_the_same_transaction()
    {
        var newcomer = await CreateAsync(_factory, "novo@exemplo.com", withWorkspace: false);
        Guid workspaceId;
        await using (var scope = ActingAs.Scope(_factory, newcomer.Id))
        {
            workspaceId = (await scope.HandleAsync<CreateWorkspaceCommand, Result<Guid>>(new CreateWorkspaceCommand("Casa", WorkspaceType.Individual, "Novo"))).Value;
        }

        await using var read = db.CreateContext(workspaceId);
        var categories = await read.Set<Category>().ToListAsync(TestContext.Current.CancellationToken);
        categories.Count.ShouldBe(DefaultCategories.Build(workspaceId).Count);
        categories.ShouldAllBe(c => c.WorkspaceId == workspaceId);
        categories.Count(c => c.IsSystem).ShouldBe(4);

        await using var other = db.CreateContext(_family.Id);
        (await other.Set<Category>().CountAsync(TestContext.Current.CancellationToken)).ShouldBe(0, "o catálogo pertence só ao espaço criado");
    }

    [Fact]
    public async Task Restore_creates_catalog_once_and_hides_system_categories()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);

        var created = (await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand())).Value;
        created.ShouldBe(DefaultCategories.Build(_family.Id).Count);
        (await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand())).Value.ShouldBe(0);

        var overview = (await QueryAsync(scope, new GetCategoriesQuery())).Value;
        overview.Expenses.Count.ShouldBe(16);
        overview.Incomes.Count.ShouldBe(9);
        overview.Expenses.Single(c => c.Name == "Alimentação").Children.Select(c => c.Name).ShouldContain("Delivery");
        overview.Expenses.ShouldNotContain(c => c.Name == "Transferência");
    }

    [Fact]
    public async Task Owner_manages_tree_with_unique_names_per_level()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        var food = (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Alimentação", CategoryKind.Expense, ExpenseClass.Essential))).Value;
        var snacks = (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Lanches", CategoryKind.Expense, ExpenseClass.Discretionary, food))).Value;

        (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("ALIMENTAÇÃO", CategoryKind.Expense, ExpenseClass.Essential))).Error.ShouldBe(CategoryErrors.DuplicateName);
        (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Alimentação", CategoryKind.Income, null))).IsSuccess.ShouldBeTrue("mesmo nome em outro tipo");
        (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Lanches", CategoryKind.Expense, ExpenseClass.Discretionary))).IsSuccess.ShouldBeTrue("mesmo nome em outro nível");
        (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Pizza", CategoryKind.Expense, ExpenseClass.Discretionary, snacks))).Error.ShouldBe(CategoryErrors.TooDeep);

        (await scope.HandleAsync<UpdateCategoryCommand, Result>(new UpdateCategoryCommand(snacks, "Lanches e cafés", ExpenseClass.Discretionary, "#EA580C"))).IsSuccess.ShouldBeTrue();
        var node = (await QueryAsync(scope, new GetCategoriesQuery())).Value.Expenses.Single(c => c.Id == food).Children.Single();
        node.Name.ShouldBe("Lanches e cafés");
        node.Color.ShouldBe("#EA580C");
    }

    [Fact]
    public async Task Archiving_parent_archives_children_and_frees_the_name()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        var leisure = (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Lazer", CategoryKind.Expense, ExpenseClass.Discretionary))).Value;
        var bars = (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Bares", CategoryKind.Expense, ExpenseClass.Discretionary, leisure))).Value;

        (await scope.HandleAsync<ArchiveCategoryCommand, Result<int>>(new ArchiveCategoryCommand(leisure))).IsSuccess.ShouldBeTrue();
        (await QueryAsync(scope, new GetCategoriesQuery())).Value.Expenses.ShouldBeEmpty();
        (await scope.HandleAsync<UnarchiveCategoryCommand, Result>(new UnarchiveCategoryCommand(bars))).Error.ShouldBe(CategoryErrors.ParentArchived);

        var newLeisure = await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Lazer", CategoryKind.Expense, ExpenseClass.Discretionary));
        newLeisure.IsSuccess.ShouldBeTrue("nome é único só entre não arquivadas");
        (await scope.HandleAsync<UnarchiveCategoryCommand, Result>(new UnarchiveCategoryCommand(leisure))).Error.ShouldBe(CategoryErrors.DuplicateName);
    }

    [Fact]
    public async Task System_categories_cannot_be_changed()
    {
        await using var scope = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand());
        Guid transferId;
        await using (var read = db.CreateContext(_family.Id))
        {
            transferId = await read.Set<Category>().Where(c => c.SystemKey == DefaultCategories.Transfer).Select(c => c.Id).SingleAsync(TestContext.Current.CancellationToken);
        }

        (await scope.HandleAsync<UpdateCategoryCommand, Result>(new UpdateCategoryCommand(transferId, "Pix", ExpenseClass.Other))).Error.ShouldBe(CategoryErrors.SystemCategory);
        (await scope.HandleAsync<ArchiveCategoryCommand, Result<int>>(new ArchiveCategoryCommand(transferId))).Error.ShouldBe(CategoryErrors.SystemCategory);
        (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Pix", CategoryKind.Expense, ExpenseClass.Other, transferId))).Error.ShouldBe(CategoryErrors.InvalidParent);
    }

    [Fact]
    public async Task Member_reads_but_cannot_manage()
    {
        await using (var owner = ActingAs.Scope(_factory, _owner.Id, _family.Id))
        {
            await owner.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Pets", CategoryKind.Expense, ExpenseClass.Essential));
        }

        await using var scope = ActingAs.Scope(_factory, _member.Id, _family.Id);
        var overview = (await QueryAsync(scope, new GetCategoriesQuery())).Value;
        overview.Expenses.ShouldHaveSingleItem();
        overview.CanManage.ShouldBeFalse();
        (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Outra", CategoryKind.Expense, ExpenseClass.Other))).Error.Code.ShouldBe("Workspace.PermissionDenied");
        (await scope.HandleAsync<RestoreDefaultCategoriesCommand, Result<int>>(new RestoreDefaultCategoriesCommand())).Error.Code.ShouldBe("Workspace.PermissionDenied");
    }

    [Fact]
    public async Task Categories_of_another_workspace_are_invisible_and_cannot_be_parents()
    {
        var stranger = await CreateAsync(_factory, "outra@exemplo.com", withWorkspace: false);
        var other = await TestWorkspaces.CreateAsync(db, stranger.Id, "Outra casa");
        Guid foreign;
        await using (var scope = ActingAs.Scope(_factory, stranger.Id, other.Id))
        {
            foreign = (await scope.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Segredo", CategoryKind.Expense, ExpenseClass.Other))).Value;
        }

        await using var mine = ActingAs.Scope(_factory, _owner.Id, _family.Id);
        (await QueryAsync(mine, new GetCategoriesQuery(true))).Value.Expenses.ShouldBeEmpty();
        (await mine.HandleAsync<CreateCategoryCommand, Result<Guid>>(new CreateCategoryCommand("Filha", CategoryKind.Expense, ExpenseClass.Other, foreign))).Error.ShouldBe(CategoryErrors.NotFound);
        (await mine.HandleAsync<UpdateCategoryCommand, Result>(new UpdateCategoryCommand(foreign, "Hackeada", ExpenseClass.Other))).Error.ShouldBe(CategoryErrors.NotFound);
        (await mine.HandleAsync<ArchiveCategoryCommand, Result<int>>(new ArchiveCategoryCommand(foreign))).Error.ShouldBe(CategoryErrors.NotFound);
    }

    [Fact]
    public async Task Api_lists_tree_and_creates_subcategory()
    {
        using var client = Client(_factory);
        await LoginAsync(client, "dono@exemplo.com", Password);
        var ct = TestContext.Current.CancellationToken;
        var baseUrl = $"api/v1/workspaces/{_family.Id}/categories";

        (await client.PostAsync($"{baseUrl}/restore-defaults", null, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var tree = await client.GetFromJsonAsync<CategoriesOverview>(baseUrl, Json, ct);
        var food = tree!.Expenses.Single(c => c.Name == "Alimentação");

        var created = await client.PostAsJsonAsync(baseUrl, new { name = "Açougue", kind = "Expense", expenseClass = "Essential", parentId = food.Id }, ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await client.PostAsJsonAsync(baseUrl, new { name = "Sem classe", kind = "Expense" }, ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var after = await client.GetFromJsonAsync<CategoriesOverview>(baseUrl, Json, ct);
        after!.Expenses.Single(c => c.Name == "Alimentação").Children.ShouldContain(c => c.Name == "Açougue");
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private static Task<Result<CategoriesOverview>> QueryAsync(AsyncServiceScope scope, GetCategoriesQuery query) =>
        scope.ServiceProvider.GetRequiredService<IQueryHandler<GetCategoriesQuery, Result<CategoriesOverview>>>().Handle(query, TestContext.Current.CancellationToken);
}
