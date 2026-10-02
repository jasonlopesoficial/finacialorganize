using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FinancialApp.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Segunda barreira de isolamento (ADR-006): preenche o <c>WorkspaceId</c> de inclusões e <b>rejeita</b> qualquer
/// gravação de entidade <see cref="IWorkspaceOwned"/> fora do workspace atual. Falha fechada: sem tenant, sem gravação.
/// Única exceção: inclusões que pertencem a um <see cref="Workspace"/> criado nesta mesma gravação (o Owner do
/// workspace novo ainda não tem tenant resolvido). Alterar ou excluir sempre exige o tenant.
/// </summary>
public sealed class TenantSaveChangesInterceptor(ITenantContext tenant) : SaveChangesInterceptor
{
    private const string WorkspaceIdProperty = nameof(IWorkspaceOwned.WorkspaceId);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Enforce(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Enforce(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Enforce(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var workspacesBeingCreated = context.ChangeTracker.Entries<Workspace>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity.Id)
            .ToHashSet();

        foreach (var entry in context.ChangeTracker.Entries<IWorkspaceOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (entry.State == EntityState.Added && workspacesBeingCreated.Contains(entry.Entity.WorkspaceId))
            {
                continue;
            }

            if (!tenant.HasWorkspace)
            {
                throw new TenantIsolationException(
                    $"Gravação de {entry.Metadata.ClrType.Name} sem workspace resolvido no contexto.");
            }

            var property = entry.Property<Guid>(WorkspaceIdProperty);
            switch (entry.State)
            {
                case EntityState.Added when property.CurrentValue == Guid.Empty:
                    property.CurrentValue = tenant.WorkspaceId;
                    break;
                case EntityState.Added:
                    EnsureCurrentWorkspace(entry, property.CurrentValue);
                    break;
                default:
                    EnsureCurrentWorkspace(entry, property.OriginalValue);
                    if (property.IsModified && property.CurrentValue != property.OriginalValue)
                    {
                        throw new TenantIsolationException(
                            $"Não é permitido mover {entry.Metadata.ClrType.Name} para outro workspace.");
                    }

                    break;
            }
        }
    }

    private void EnsureCurrentWorkspace(EntityEntry entry, Guid workspaceId)
    {
        if (workspaceId != tenant.WorkspaceId)
        {
            throw new TenantIsolationException(
                $"Tentativa de gravar {entry.Metadata.ClrType.Name} de outro workspace.");
        }
    }
}

/// <summary>Violação de isolamento entre workspaces. Sempre um defeito: nunca deve ser tratada como fluxo de negócio.</summary>
public sealed class TenantIsolationException(string message) : InvalidOperationException(message);
