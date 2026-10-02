using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FluentValidation;

namespace FinancialApp.Application.Workspaces;

/// <summary>Cria o workspace do usuário atual, que vira Owner (FIN-008, BR-WS-001/004). Não exige workspace atual.</summary>
public sealed record CreateWorkspaceCommand(string Name, WorkspaceType Type, string OwnerDisplayName) : ICommand<Result<Guid>>;

public sealed class CreateWorkspaceValidator : AbstractValidator<CreateWorkspaceCommand>
{
    public CreateWorkspaceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe um nome.")
            .Length(Workspace.NameMinLength, Workspace.NameMaxLength).WithMessage("O nome deve ter entre 2 e 60 caracteres.");
        RuleFor(x => x.Type).IsInEnum();
    }
}

public sealed class CreateWorkspaceHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IWorkspaceDirectory directory,
    IAuditService audit,
    TimeProvider clock) : ICommandHandler<CreateWorkspaceCommand, Result<Guid>>
{
    public static readonly Error AlreadyOwnsType = Error.Conflict(
        "Workspace.AlreadyOwnsType",
        "Você já tem um espaço deste tipo. Por enquanto, cada pessoa pode ter um espaço individual e um familiar.");

    public async Task<Result<Guid>> Handle(CreateWorkspaceCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Error.Unauthorized("Auth.Required", "Entre na sua conta para continuar.");
        }

        // BR-WS-004: no MVP, no máximo 1 Individual e 1 Family como Owner (cada um exige assinatura própria, D2).
        var memberships = await directory.GetMembershipsAsync(userId, cancellationToken);
        if (memberships.Any(m => m.Role == WorkspaceRole.Owner && m.Type == command.Type))
        {
            return AlreadyOwnsType;
        }

        var created = Workspace.Create(command.Name, command.Type, userId, command.OwnerDisplayName, clock.GetUtcNow());
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Workspace>().Add(created.Value);

        // FIN-034: categorias padrão na mesma transação, para o espaço nunca existir sem elas.
        db.Set<FinancialApp.Domain.Categories.Category>().AddRange(FinancialApp.Application.Categories.DefaultCategories.Build(created.Value.Id));
        await db.SaveChangesAsync(cancellationToken);

        await audit.RecordAsync(
            new AuditEntry("workspace.created", nameof(Workspace), created.Value.Id, new Dictionary<string, string> { ["type"] = command.Type.ToString() }),
            cancellationToken);
        return created.Value.Id;
    }
}
