using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FinancialApp.Web.Observability;

/// <summary>
/// Garante um CorrelationId por requisição (docs/22-observability.md): aceita o cabeçalho do cliente apenas se for
/// seguro (alfanumérico, até 64 caracteres), senão usa o TraceId do OpenTelemetry. Ecoa na resposta e entra no
/// escopo de log de todas as mensagens da requisição.
/// </summary>
public sealed partial class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = Resolve(context);
        context.Items[ItemKey] = correlationId;
        Activity.Current?.SetTag("correlation.id", correlationId);

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object> { [ItemKey] = correlationId }))
        {
            await next(context);
        }
    }

    private static string Resolve(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        if (!string.IsNullOrEmpty(incoming) && SafeId().IsMatch(incoming))
        {
            return incoming;
        }

        return Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
    }

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$")]
    private static partial Regex SafeId();
}
