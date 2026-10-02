using System.Security.Claims;
using FinancialApp.Application.Common.Abstractions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace FinancialApp.Web.Identity;

/// <summary>
/// Usuário atual para a Application. Em requisições HTTP vem do <c>HttpContext</c>; em circuitos interativos do
/// Blazor (sem HttpContext) vem do <see cref="CircuitUserAccessor"/>, mantido pelo <see cref="UserCircuitHandler"/>.
/// </summary>
public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor, CircuitUserAccessor circuitUser) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User ?? circuitUser.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId =>
        IsAuthenticated && Guid.TryParse(Principal!.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}

/// <summary>Usuário do circuito Blazor atual (escopo do circuito).</summary>
public sealed class CircuitUserAccessor
{
    public ClaimsPrincipal? User { get; internal set; }
}

/// <summary>
/// Mantém <see cref="CircuitUserAccessor"/> sincronizado com o estado de autenticação do circuito
/// (padrão da documentação "Access server-side Blazor services from a different DI scope").
/// </summary>
public sealed class UserCircuitHandler(AuthenticationStateProvider authenticationStateProvider, CircuitUserAccessor accessor)
    : CircuitHandler, IDisposable
{
    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationChanged;
        return base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public override async Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var state = await authenticationStateProvider.GetAuthenticationStateAsync();
        accessor.User = state.User;
    }

    public void Dispose() => authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationChanged;

    private void OnAuthenticationChanged(Task<AuthenticationState> task) =>
        _ = UpdateAsync(task);

    private async Task UpdateAsync(Task<AuthenticationState> task)
    {
        var state = await task;
        accessor.User = state.User;
    }
}
