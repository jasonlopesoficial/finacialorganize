using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Web.Observability;

namespace FinancialApp.Web.Identity;

/// <summary>
/// Dados da requisição HTTP atual para auditoria. Em circuitos interativos do Blazor não há HttpContext:
/// os valores ficam nulos (as telas de conta, que mais auditam, rodam em Static SSR).
/// </summary>
public sealed class HttpRequestContext(IHttpContextAccessor accessor) : IRequestContext
{
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    public string? CorrelationId => accessor.HttpContext?.Items[CorrelationIdMiddleware.ItemKey] as string;
}
