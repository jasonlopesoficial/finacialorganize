using FinancialApp.Web.Observability;
using FinancialApp.Web.Security;

namespace FinancialApp.Web.Api;

public static class ApiExtensions
{
    public const string BasePath = "/api";
    public const string V1 = "/api/v1";

    public static IServiceCollection AddApi(this IServiceCollection services)
    {
        services.AddOpenApi("v1");

        // Enums como texto ("Checking"), estáveis para clientes e legíveis no OpenAPI.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        services.AddProblemDetails(options => options.CustomizeProblemDetails = ctx =>
        {
            if (ctx.HttpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemKey, out var correlationId))
            {
                ctx.ProblemDetails.Extensions["correlationId"] = correlationId;
            }
        });

        return services;
    }

    /// <summary>
    /// Grupo raiz <c>/api/v1</c> (ADR-011: versão por segmento de URL). Módulos registram seus grupos a partir dele,
    /// por exemplo <c>v1.MapGroup("/workspaces/{workspaceId:guid}/accounts")</c>. Documento OpenAPI fora de produção.
    /// </summary>
    public static RouteGroupBuilder MapApi(this WebApplication app)
    {
        if (!app.Environment.IsProduction())
        {
            app.MapOpenApi("/openapi/{documentName}.json");
        }

        var v1 = app.MapGroup(V1).RequireRateLimiting(RateLimitPolicies.ApiDefault);

        // Metadados públicos da API (sem dados de usuário): permite ao cliente verificar a versão suportada.
        v1.MapGet("/meta", () => TypedResults.Ok(new ApiMeta("v1")))
            .WithName("GetApiMeta")
            .WithTags("Meta");

        return v1;
    }

    /// <summary>
    /// Tratamento de erros por área. UI: página de erro e "não encontrada" do Blazor (no pipeline principal, pois o
    /// re-execute precisa ocorrer antes do roteamento). <c>/api</c>: exceções e respostas sem corpo viram
    /// ProblemDetails JSON, sem re-execute.
    /// </summary>
    public static WebApplication UseErrorHandlingPerArea(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

        app.UseWhen(
            ctx => ctx.Request.Path.StartsWithSegments(BasePath),
            api =>
            {
                api.UseExceptionHandler();
                api.UseMiddleware<ApiProblemStatusCodeMiddleware>();
            });

        return app;
    }
}

public sealed record ApiMeta(string Version);
