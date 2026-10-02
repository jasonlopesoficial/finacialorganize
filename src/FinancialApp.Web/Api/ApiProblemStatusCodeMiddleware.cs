using Microsoft.AspNetCore.Diagnostics;

namespace FinancialApp.Web.Api;

/// <summary>
/// Em <c>/api</c>, desliga o re-execute das páginas de status do Blazor e transforma respostas de erro sem corpo
/// (ex.: 404 de rota inexistente, 405) em ProblemDetails JSON.
/// </summary>
public sealed class ApiProblemStatusCodeMiddleware(RequestDelegate next, IProblemDetailsService problemDetails)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
        {
            statusCodePages.Enabled = false;
        }

        await next(context);

        var response = context.Response;
        if (response.HasStarted
            || response.StatusCode < StatusCodes.Status400BadRequest
            || response.ContentLength is not null
            || !string.IsNullOrEmpty(response.ContentType))
        {
            return;
        }

        await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = response.StatusCode },
        });
    }
}
