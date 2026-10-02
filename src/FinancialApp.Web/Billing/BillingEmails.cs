using System.Globalization;
using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Web.Email;
using FinancialApp.Web.Identity;

namespace FinancialApp.Web.Billing;

/// <summary>
/// E-mails do ciclo de cobrança (docs/13 §13; tom de docs/03: claro, calmo, sem culpa). Ao contrário dos e-mails da
/// conta, falhas propagam: quem chama é o outbox, que tenta de novo.
/// </summary>
public sealed class BillingEmails(EmailRenderer renderer, IEmailSender sender, AccountLinks links) : IBillingNotifier
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly TimeZoneInfo Brasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task SendAsync(BillingNotice notice, CancellationToken cancellationToken)
    {
        var message = await renderer.RenderAsync(notice.RecipientEmail, Compose(notice, links.Absolute("assinatura")));
        await sender.SendAsync(message, cancellationToken);
    }

    internal static EmailContent Compose(BillingNotice n, string subscriptionUrl)
    {
        var price = n.Amount.ToString("C", PtBr);
        var date = n.Date is { } value ? TimeZoneInfo.ConvertTime(value, Brasilia).ToString("dd/MM/yyyy", PtBr) : string.Empty;
        var space = $"\"{n.WorkspaceName}\"";
        return n.Kind switch
        {
            BillingNoticeKind.TrialStarted => new EmailContent(
                "Seus 30 dias grátis começaram",
                $"Nada será cobrado até {date}.",
                "Período gratuito iniciado",
                [
                    $"O período gratuito de {space} vai até {date}. Nada é cobrado antes disso.",
                    $"Depois, a assinatura custa {price} por mês no cartão cadastrado. Você pode cancelar a qualquer momento antes do fim do período, sem custo.",
                    "Vamos lembrar você 7, 3 e 1 dia antes da primeira cobrança.",
                ],
                "Ver minha assinatura",
                subscriptionUrl),
            BillingNoticeKind.TrialEnding => new EmailContent(
                n.DaysLeft == 1 ? "Seu período gratuito termina amanhã" : $"Seu período gratuito termina em {n.DaysLeft} dias",
                $"A primeira cobrança de {price} acontece em {date}.",
                "Lembrete do fim do período gratuito",
                [
                    $"O período gratuito de {space} termina em {date}. Nessa data cobraremos {price} no cartão cadastrado.",
                    "Se quiser continuar, não precisa fazer nada. Se preferir não continuar, cancele antes dessa data pela página da assinatura.",
                ],
                "Revisar assinatura",
                subscriptionUrl),
            BillingNoticeKind.PaymentReceived => new EmailContent(
                "Pagamento confirmado",
                $"Recebemos {price}. Obrigado!",
                "Pagamento confirmado",
                [$"Recebemos o pagamento de {price} da assinatura de {space}. Seu acesso está garantido até {date}."],
                "Ver pagamentos",
                subscriptionUrl),
            BillingNoticeKind.PaymentFailed => new EmailContent(
                "Não conseguimos processar o pagamento",
                "Seu acesso continua normal por enquanto.",
                "Pagamento não aprovado",
                [
                    $"A cobrança de {price} da assinatura de {space} não foi aprovada. Isso acontece, por exemplo, com cartão vencido ou sem limite.",
                    "Seu acesso continua normal por 7 dias. Atualize o cartão para evitar a suspensão; o processador tentará a cobrança novamente.",
                ],
                "Atualizar cartão",
                subscriptionUrl),
            BillingNoticeKind.SubscriptionSuspended => new EmailContent(
                "Assinatura suspensa: acesso somente leitura",
                "Seus dados estão seguros. Atualize o cartão para voltar a editar.",
                "Assinatura suspensa",
                [
                    $"Como o pagamento de {space} continua pendente, o espaço passou para somente leitura. Nada foi apagado: você pode consultar e exportar seus dados.",
                    "Assim que o pagamento for aprovado, tudo volta ao normal na hora.",
                ],
                "Regularizar pagamento",
                subscriptionUrl),
            _ => new EmailContent(
                "Assinatura cancelada",
                $"Seu acesso continua até {date}.",
                "Assinatura cancelada",
                [
                    $"A assinatura de {space} foi cancelada e não haverá novas cobranças.",
                    $"Você continua com acesso completo até {date}. Depois disso, ainda poderá exportar seus dados.",
                ],
                "Ver assinatura",
                subscriptionUrl,
                "Se não foi você quem cancelou, entre em contato com o suporte."),
        };
    }
}
