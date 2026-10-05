using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Imports;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Imports;

namespace FinancialApp.Web.Api.V1;

/// <summary>
/// Arquivo em Base64 num corpo JSON (não multipart: formulário de outro site não envia JSON sem preflight). <c>Sheet</c>: aba
/// da planilha XLSX (FIN-101); nula = a primeira.
/// </summary>
public sealed record ImportUploadRequest(Guid AccountId, string FileName, string ContentBase64, string? Sheet = null);

public sealed record ImportRowDecisionRequest(ImportDecision Decision, Guid? CategoryId, bool? CreateRule);

/// <summary><c>/workspaces/{workspaceId}/imports</c> (FIN-097..100): enviar → mapear (CSV) → revisar → confirmar → desfazer.</summary>
public static class ImportsEndpoints
{
    public static RouteGroupBuilder MapImportsEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}").RequireAuthorization().WithTags("Imports");

        group.MapGet("/imports", async (IQueryHandler<GetImportsQuery, Result<IReadOnlyList<ImportSummary>>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetImportsQuery(), ct)).ToHttpResult())
            .WithName("ListImports");

        group.MapPost("/imports", async (Guid workspaceId, ImportUploadRequest body, ICommandHandler<UploadStatementCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                byte[] content;
                try
                {
                    content = Convert.FromBase64String(body.ContentBase64 ?? string.Empty);
                }
                catch (FormatException)
                {
                    return Result.Failure(Error.Validation("Import.InvalidContent", "Conteúdo do arquivo inválido (Base64).")).ToHttpResult();
                }

                return (await handler.Handle(new UploadStatementCommand(body.AccountId, body.FileName, content, body.Sheet), ct))
                    .ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/imports/{id}", new CreatedResponse(id)));
            })
            .WithName("UploadStatement");

        group.MapGet("/imports/{batchId:guid}", async (Guid batchId, IQueryHandler<GetImportBatchQuery, Result<ImportBatchView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetImportBatchQuery(batchId), ct)).ToHttpResult())
            .WithName("GetImport");

        group.MapPost("/imports/{batchId:guid}/mapping", async (Guid batchId, CsvMapping body, ICommandHandler<MapCsvColumnsCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new MapCsvColumnsCommand(batchId, body), ct)).ToHttpResult())
            .WithName("MapImportColumns");

        group.MapPut("/imports/{batchId:guid}/rows/{rowNumber:int}", async (Guid batchId, int rowNumber, ImportRowDecisionRequest body, ICommandHandler<DecideImportRowCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DecideImportRowCommand(batchId, rowNumber, body.Decision, body.CategoryId, body.CreateRule ?? false), ct)).ToHttpResult())
            .WithName("DecideImportRow");

        group.MapPost("/imports/{batchId:guid}/confirm", async (Guid batchId, ICommandHandler<ConfirmImportCommand, Result<int>> handler, CancellationToken ct) =>
                (await handler.Handle(new ConfirmImportCommand(batchId), ct)).ToHttpResult(count => TypedResults.Ok(new { imported = count })))
            .WithName("ConfirmImport");

        group.MapPost("/imports/{batchId:guid}/undo", async (Guid batchId, ICommandHandler<UndoImportCommand, Result<int>> handler, CancellationToken ct) =>
                (await handler.Handle(new UndoImportCommand(batchId), ct)).ToHttpResult(count => TypedResults.Ok(new { removed = count })))
            .WithName("UndoImport");

        group.MapPost("/imports/{batchId:guid}/cancel", async (Guid batchId, ICommandHandler<CancelImportCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new CancelImportCommand(batchId), ct)).ToHttpResult())
            .WithName("CancelImport");

        group.MapGet("/categorization-rules", async (IQueryHandler<GetCategorizationRulesQuery, Result<IReadOnlyList<CategorizationRuleView>>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetCategorizationRulesQuery(), ct)).ToHttpResult())
            .WithName("ListCategorizationRules");

        group.MapDelete("/categorization-rules/{ruleId:guid}", async (Guid ruleId, ICommandHandler<DeleteCategorizationRuleCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteCategorizationRuleCommand(ruleId), ct)).ToHttpResult())
            .WithName("DeleteCategorizationRule");

        return v1;
    }
}
