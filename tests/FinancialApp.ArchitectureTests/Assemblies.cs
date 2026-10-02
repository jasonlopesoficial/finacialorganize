using System.Reflection;

namespace FinancialApp.ArchitectureTests;

internal static class Assemblies
{
    public static readonly Assembly Domain = typeof(FinancialApp.Domain.Common.Entity).Assembly;
    public static readonly Assembly Application = typeof(FinancialApp.Application.DependencyInjection).Assembly;
    public static readonly Assembly Infrastructure = typeof(FinancialApp.Infrastructure.DependencyInjection).Assembly;
    public static readonly Assembly Web = typeof(Program).Assembly;

    public static readonly Assembly[] Production = [Domain, Application, Infrastructure, Web];
}
