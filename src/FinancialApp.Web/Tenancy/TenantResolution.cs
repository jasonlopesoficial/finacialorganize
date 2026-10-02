using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace FinancialApp.Web.Tenancy;

/// <summary>Resolve o workspace em requisições HTTP autenticadas (páginas, prerender e API). Ignora arquivos estáticos.</summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    private static readonly string[] SkippedPrefixes = ["/_framework", "/_blazor", "/_content", "/health", "/openapi", "/css", "/lib"];

    public async Task InvokeAsync(HttpContext context, WorkspaceSelector selector)
    {
        var path = context.Request.Path;
        var skip = Path.HasExtension(path.Value) || SkippedPrefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
        if (!skip && Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await selector.ResolveAsync(userId, context.RequestAborted);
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
