using System.Security.Claims;
using FinancialApp.Application.Workspaces;
using FinancialApp.Infrastructure.Tenancy;
using FinancialApp.Web.Api;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace FinancialApp.Web.Tenancy;

/// <summary>
/// Resolve o workspace em requisições HTTP autenticadas (páginas, prerender e API). Ignora arquivos estáticos.
/// Na API, o workspace vem da rota <c>/api/v1/workspaces/{workspaceId}</c> e só vale se o usuário for membro ativo;
/// caso contrário a resposta é 404 (não revela se o workspace existe). Fora dela, vale a preferência do usuário.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    private const string WorkspaceRoutePrefix = ApiExtensions.V1 + "/workspaces";

    private static readonly string[] SkippedPrefixes = ["/_framework", "/_blazor", "/_content", "/health", "/openapi", "/css", "/lib", "/webhooks"];

    public async Task InvokeAsync(HttpContext context, WorkspaceSelector selector, IWorkspaceDirectory directory, TenantContext tenant)
    {
        var path = context.Request.Path;
        var skip = Path.HasExtension(path.Value) || SkippedPrefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
        if (!skip && Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            if (path.StartsWithSegments(WorkspaceRoutePrefix, StringComparison.OrdinalIgnoreCase, out var rest))
            {
                var segment = rest.Value?.TrimStart('/').Split('/')[0];
                if (!Guid.TryParse(segment, out var workspaceId) || await directory.GetRoleAsync(workspaceId, userId, context.RequestAborted) is null)
                {
                    await Domain.Common.Error.NotFound("Workspace.NotFound", "Espaço financeiro não encontrado.").ToProblem().ExecuteAsync(context);
                    return;
                }

                tenant.Set(workspaceId);
            }
            else
            {
                await selector.ResolveAsync(userId, context.RequestAborted);
            }
        }

        await next(context);
    }
}

/// <summary>Resolve o workspace no início de cada circuito interativo (escopo próprio, sem HttpContext).</summary>
public sealed class TenantCircuitHandler(AuthenticationStateProvider authentication, WorkspaceSelector selector) : CircuitHandler
{
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await authentication.GetAuthenticationStateAsync();
        if (Guid.TryParse(state.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await selector.ResolveAsync(userId, cancellationToken);
        }
    }
}
