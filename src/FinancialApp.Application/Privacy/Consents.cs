using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Privacy;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FinancialApp.Application.Privacy;

/// <summary>Registra o aceite das versões vigentes dos documentos informados (FIN-091).</summary>
public sealed record AcceptLegalDocumentsCommand(Guid UserId, IReadOnlyCollection<LegalDocumentType> Documents) : ICommand<Result>;

public sealed class AcceptLegalDocumentsValidator : AbstractValidator<AcceptLegalDocumentsCommand>
{
    public AcceptLegalDocumentsValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Documents).NotEmpty().WithMessage("Informe ao menos um documento.");
        RuleForEach(x => x.Documents).IsInEnum();
    }
}

public sealed class AcceptLegalDocumentsHandler(
    IAppDbContext db,
    IRequestContext request,
    IAuditService audit,
    IOptions<LegalDocumentsOptions> legal,
    TimeProvider clock) : ICommandHandler<AcceptLegalDocumentsCommand, Result>
{
    public async Task<Result> Handle(AcceptLegalDocumentsCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var accepted = command.Documents.Distinct()
            .Select(type => ConsentRecord.Accept(
                command.UserId, type, legal.Value.CurrentVersionOf(type), now, request.IpAddress, request.UserAgent))
            .ToList();

        db.Set<ConsentRecord>().AddRange(accepted);
        await db.SaveChangesAsync(cancellationToken);

        await audit.RecordAsync(
            new AuditEntry(
                AuditActions.ConsentAccepted,
                EntityType: nameof(ConsentRecord),
                Metadata: accepted.ToDictionary(c => c.DocumentType.ToString(), c => c.DocumentVersion),
                ActorUserId: command.UserId),
            cancellationToken);

        return Result.Success();
    }
}

/// <summary>Documentos obrigatórios cuja versão vigente o usuário ainda não aceitou.</summary>
public sealed record GetPendingLegalDocumentsQuery(Guid UserId) : IQuery<Result<IReadOnlyList<LegalDocumentType>>>;

public sealed class GetPendingLegalDocumentsHandler(IAppDbContext db, IOptions<LegalDocumentsOptions> legal)
    : IQueryHandler<GetPendingLegalDocumentsQuery, Result<IReadOnlyList<LegalDocumentType>>>
{
    public async Task<Result<IReadOnlyList<LegalDocumentType>>> Handle(GetPendingLegalDocumentsQuery query, CancellationToken cancellationToken)
    {
        var accepted = await db.Set<ConsentRecord>()
            .Where(c => c.UserId == query.UserId)
            .Select(c => new { c.DocumentType, c.DocumentVersion })
            .ToListAsync(cancellationToken);

        IReadOnlyList<LegalDocumentType> pending = LegalDocumentsOptions.Required
            .Where(type => !accepted.Any(a => a.DocumentType == type && a.DocumentVersion == legal.Value.CurrentVersionOf(type)))
            .ToList();

        return Result.Success(pending);
    }
}
