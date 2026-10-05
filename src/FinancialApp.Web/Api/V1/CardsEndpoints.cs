using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;

namespace FinancialApp.Web.Api.V1;

public sealed record CreditCardRequest(
    string Name,
    CardBrand Brand,
    decimal CreditLimit,
    int ClosingDay,
    int DueDay,
    Guid? PaymentAccountId,
    string? Last4,
    string? Color,
    bool? ClosingDayPurchaseGoesToNextInvoice);

public sealed record CardPurchaseRequest(string Description, decimal Amount, DateOnly Date, Guid CategoryId, int? Installments, IReadOnlyList<string>? Tags, string? Notes);

public sealed record CardPurchaseUpdateRequest(string Description, decimal Amount, DateOnly Date, Guid CategoryId, IReadOnlyList<string>? Tags, string? Notes);

public sealed record InvoicePaymentRequest(Guid AccountId, decimal Amount, DateOnly? Date);

/// <summary>Cartões, compras e faturas (docs/10-api-design.md §8.7). Mês de referência no formato <c>yyyy-MM</c>.</summary>
public static class CardsEndpoints
{
    public sealed record AnticipateRequest(int Count, decimal? Discount);

    public sealed record RefundPlanRequest(bool RefundBilled);

    public static RouteGroupBuilder MapCardsEndpoints(this RouteGroupBuilder v1)
    {
        var cards = v1.MapGroup("/workspaces/{workspaceId:guid}/credit-cards").RequireAuthorization().WithTags("CreditCards");

        // FIN-043: compras parceladas — situação das parcelas, antecipação e estorno.
        var plans = v1.MapGroup("/workspaces/{workspaceId:guid}/installment-plans").RequireAuthorization().WithTags("CreditCards");
        plans.MapGet("/{planId:guid}", async (Guid planId, IQueryHandler<GetInstallmentPlanQuery, Result<InstallmentPlanView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetInstallmentPlanQuery(planId), ct)).ToHttpResult())
            .WithName("GetInstallmentPlan");
        plans.MapPost("/{planId:guid}/anticipate", async (Guid planId, AnticipateRequest body, ICommandHandler<AnticipateInstallmentsCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new AnticipateInstallmentsCommand(planId, body.Count, body.Discount ?? 0m), ct)).ToHttpResult())
            .WithName("AnticipateInstallments");
        plans.MapPost("/{planId:guid}/refund", async (Guid planId, RefundPlanRequest body, ICommandHandler<RefundInstallmentPlanCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new RefundInstallmentPlanCommand(planId, body.RefundBilled), ct)).ToHttpResult())
            .WithName("RefundInstallmentPlan");

        cards.MapGet("/", async (bool? includeArchived, IQueryHandler<GetCreditCardsQuery, Result<CreditCardsOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetCreditCardsQuery(includeArchived ?? false), ct)).ToHttpResult())
            .WithName("ListCreditCards");

        cards.MapPost("/", async (Guid workspaceId, CreditCardRequest body, ICommandHandler<CreateCreditCardCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateCreditCardCommand(body.Name, body.Brand, body.CreditLimit, body.ClosingDay, body.DueDay, body.PaymentAccountId, body.Last4, body.Color, body.ClosingDayPurchaseGoesToNextInvoice ?? true), ct))
                    .ToHttpResult(id => TypedResults.Created($"{ApiExtensions.V1}/workspaces/{workspaceId}/credit-cards/{id}", new CreatedResponse(id))))
            .WithName("CreateCreditCard");

        cards.MapPut("/{cardId:guid}", async (Guid cardId, CreditCardRequest body, ICommandHandler<UpdateCreditCardCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateCreditCardCommand(cardId, body.Name, body.Brand, body.CreditLimit, body.ClosingDay, body.DueDay, body.PaymentAccountId, body.Last4, body.Color, body.ClosingDayPurchaseGoesToNextInvoice ?? true), ct)).ToHttpResult())
            .WithName("UpdateCreditCard");

        cards.MapPost("/{cardId:guid}/archive", async (Guid cardId, ICommandHandler<ArchiveCreditCardCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new ArchiveCreditCardCommand(cardId), ct)).ToHttpResult())
            .WithName("ArchiveCreditCard");

        cards.MapPost("/{cardId:guid}/unarchive", async (Guid cardId, ICommandHandler<UnarchiveCreditCardCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UnarchiveCreditCardCommand(cardId), ct)).ToHttpResult())
            .WithName("UnarchiveCreditCard");

        cards.MapDelete("/{cardId:guid}", async (Guid cardId, ICommandHandler<DeleteCreditCardCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DeleteCreditCardCommand(cardId), ct)).ToHttpResult())
            .WithName("DeleteCreditCard");

        cards.MapGet("/{cardId:guid}/invoices", async (Guid cardId, int? monthsBack, int? monthsAhead, IQueryHandler<GetCardInvoicesQuery, Result<CardInvoicesView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetCardInvoicesQuery(cardId, monthsBack ?? 3, monthsAhead ?? 12), ct)).ToHttpResult())
            .WithName("ListCardInvoices");

        cards.MapPost("/{cardId:guid}/invoices/{referenceMonth}/payments", async (Guid cardId, string referenceMonth, InvoicePaymentRequest body, ICommandHandler<PayInvoiceCommand, Result<Guid>> handler, CancellationToken ct) =>
            {
                if (!DateOnly.TryParseExact(referenceMonth + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month))
                {
                    return Error.Validation("CreditCard.InvalidReferenceMonth", "Mês de referência no formato yyyy-MM.").ToProblem();
                }

                return (await handler.Handle(new PayInvoiceCommand(cardId, month, body.AccountId, body.Amount, body.Date), ct)).ToHttpResult(id => TypedResults.Ok(new CreatedResponse(id)));
            })
            .WithName("PayCardInvoice");

        cards.MapPost("/{cardId:guid}/purchases", async (Guid cardId, CardPurchaseRequest body, ICommandHandler<CreateCardPurchaseCommand, Result<Guid>> handler, CancellationToken ct) =>
                (await handler.Handle(new CreateCardPurchaseCommand(cardId, body.Description, body.Amount, body.Date, body.CategoryId, body.Installments ?? 1, body.Tags, body.Notes), ct)).ToHttpResult(id => TypedResults.Ok(new CreatedResponse(id))))
            .WithName("CreateCardPurchase");

        v1.MapPut("/workspaces/{workspaceId:guid}/card-purchases/{transactionId:guid}", async (Guid transactionId, CardPurchaseUpdateRequest body, ICommandHandler<UpdateCardPurchaseCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new UpdateCardPurchaseCommand(transactionId, body.Description, body.Amount, body.Date, body.CategoryId, body.Tags, body.Notes), ct)).ToHttpResult())
            .RequireAuthorization()
            .WithTags("CreditCards")
            .WithName("UpdateCardPurchase");

        return v1;
    }
}
