using System.Net;
using System.Text.Json;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Infrastructure.Auditing;

/// <summary>
/// Grava <see cref="AuditLog"/> num escopo próprio (commit independente da unidade de trabalho atual), com
/// metadados sanitizados. Ator, workspace e dados da requisição vêm do contexto corrente.
/// </summary>
public sealed class AuditService(
    IServiceScopeFactory scopeFactory,
    ICurrentUser currentUser,
    ITenantContext tenant,
    IRequestContext request,
    TimeProvider clock) : IAuditService
{
    private const int MaxUserAgentLength = 300;

    public async Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        var actorUserId = entry.ActorUserId ?? currentUser.UserId;
        var log = new AuditLog
        {
            OccurredAt = clock.GetUtcNow(),
            WorkspaceId = tenant.HasWorkspace ? tenant.WorkspaceId : null,
            ActorUserId = actorUserId,
            ActorType = actorUserId is null ? AuditActorType.System : AuditActorType.User,
            Action = entry.Action,
            EntityType = entry.EntityType,
            EntityId = entry.EntityId,
            Changes = entry.Metadata is { Count: > 0 } ? JsonSerializer.Serialize(AuditSanitizer.Sanitize(entry.Metadata)) : null,
            Result = entry.Succeeded ? AuditResult.Success : AuditResult.Failure,
            IpAddress = IPAddress.TryParse(request.IpAddress, out var ip) ? ip : null,
            UserAgent = request.UserAgent is { Length: > MaxUserAgentLength } ua ? ua[..MaxUserAgentLength] : request.UserAgent,
            CorrelationId = request.CorrelationId,
        };

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Mascara valores cujas chaves indicam segredo ou dado de cartão (defesa extra: o chamador já não deve enviá-los).</summary>
public static class AuditSanitizer
{
    public const string Redacted = "[REDACTED]";

    private static readonly string[] SensitiveKeyFragments =
        ["password", "senha", "token", "code", "codigo", "secret", "cvv", "card", "cartao", "pan", "authenticator"];

    public static IReadOnlyDictionary<string, string> Sanitize(IReadOnlyDictionary<string, string> metadata) =>
        metadata.ToDictionary(
            kv => kv.Key,
            kv => SensitiveKeyFragments.Any(f => kv.Key.Contains(f, StringComparison.OrdinalIgnoreCase)) ? Redacted : kv.Value);
}

/// <summary>Contexto vazio para execuções fora de requisição HTTP (jobs). A Web registra a implementação real.</summary>
public sealed class EmptyRequestContext : IRequestContext
{
    public string? IpAddress => null;

    public string? UserAgent => null;

    public string? CorrelationId => null;
}
