using NetArchTest.Rules;

namespace FinancialApp.ArchitectureTests;

/// <summary>Regras de dependência do CLAUDE.md §3 e ADR-005.</summary>
public sealed class LayerDependencyTests
{
    [Fact]
    public void Domain_depends_on_nothing_else()
    {
        var result = Types.InAssembly(Assemblies.Domain)
            .ShouldNot()
            .HaveDependencyOnAny(
                "FinancialApp.Application",
                "FinancialApp.Infrastructure",
                "FinancialApp.Web",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "Npgsql",
                "FluentValidation")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_web()
    {
        var result = Types.InAssembly(Assemblies.Application)
            .ShouldNot()
            .HaveDependencyOnAny(
                "FinancialApp.Infrastructure",
                "FinancialApp.Web",
                "Microsoft.AspNetCore",
                "Npgsql",
                "Hangfire")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_web()
    {
        var result = Types.InAssembly(Assemblies.Infrastructure)
            .ShouldNot()
            .HaveDependencyOn("FinancialApp.Web")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Blazor_components_do_not_access_the_database_directly()
    {
        var result = Types.InAssembly(Assemblies.Web)
            .That()
            .ResideInNamespaceStartingWith("FinancialApp.Web.Components")
            .ShouldNot()
            .HaveDependencyOnAny("FinancialApp.Infrastructure.Persistence", "Microsoft.EntityFrameworkCore", "Npgsql")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    /// <summary>FIN-087: a área administrativa (Infrastructure.Admin e telas Components.Admin) nunca toca dados financeiros dos clientes.</summary>
    [Fact]
    public void Admin_area_never_depends_on_customer_financial_data()
    {
        string[] financial =
        [
            "FinancialApp.Domain.Accounts", "FinancialApp.Domain.Transactions", "FinancialApp.Domain.CreditCards", "FinancialApp.Domain.Debts",
            "FinancialApp.Domain.Budgets", "FinancialApp.Domain.Recurring", "FinancialApp.Domain.Categories", "FinancialApp.Domain.Imports",
            "FinancialApp.Domain.Onboarding", "FinancialApp.Domain.Engines", "FinancialApp.Application.Transactions", "FinancialApp.Application.Accounts",
        ];

        var infrastructure = Types.InAssembly(Assemblies.Infrastructure).That().ResideInNamespace("FinancialApp.Infrastructure.Admin")
            .ShouldNot().HaveDependencyOnAny(financial).GetResult();
        var web = Types.InAssembly(Assemblies.Web).That().ResideInNamespaceStartingWith("FinancialApp.Web.Components.Admin")
            .ShouldNot().HaveDependencyOnAny(financial).GetResult();

        infrastructure.IsSuccessful.ShouldBeTrue(Describe(infrastructure));
        web.IsSuccessful.ShouldBeTrue(Describe(web));
    }

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        "Tipos que violam a regra: " + string.Join(", ", result.FailingTypeNames ?? []);
}
