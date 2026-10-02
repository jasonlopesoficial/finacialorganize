# ADR-007 — Abstração de gateway de pagamento (`IPaymentGateway`)

- **Status:** Aceito (escolha do provedor inicial pendente — decisão D1)
- **Data:** 2026-10-01

## Context
Assinatura de R$ 19,90/mês com trial de 30 dias condicionado a meio de pagamento válido. Não podemos armazenar PAN/CVV. Mercado Pago é forte candidato no Brasil, mas não queremos acoplamento. O estado da assinatura deve ser decidido pelo backend a partir de webhooks.

## Decision
- Porta `IPaymentGateway` na Application, com operações de alto nível (nomes provisórios): `CreateCustomerAsync`, `CreateSubscriptionAsync` (com trial), `UpdatePaymentMethodAsync`, `CancelSubscriptionAsync`, `PauseSubscriptionAsync`/`ResumeSubscriptionAsync` (se suportado), `GetSubscriptionAsync`, `ParseWebhookAsync` (valida assinatura e normaliza em `PaymentGatewayEvent`).
- Tokenização **no navegador** pelo SDK oficial do provedor; o servidor recebe apenas o token (escopo PCI reduzido).
- Recorrência **gerenciada pelo gateway** (decisão D4 recomendada); a aplicação reage a eventos normalizados.
- Webhooks entram por Inbox idempotente (`UNIQUE(provider, external_event_id)`), processados por job.
- Implementações: `FakePaymentGateway` (dev/testes, primeira a ser criada) e `MercadoPagoPaymentGateway` (após validação). Stripe como alternativa.
- Persistimos apenas: provider, customer id, subscription id, payment method id/token, brand, last4, mês/ano de expiração.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Porta própria + adaptadores (escolhida) | Troca de provedor viável; testes com fake; desenvolvimento desacoplado da homologação | Mínimo denominador comum entre provedores; mapeamento de estados |
| SDK do Mercado Pago direto nos handlers | Menos código inicial | Acoplamento; difícil testar; troca cara |
| Cobrança recorrente orquestrada pela aplicação (cartão salvo) | Controle total do dunning | Mais código, mais escopo PCI, mais risco |

## Consequences
- Os endpoints, nomes de eventos e capacidades (trial com cartão, validação do cartão, pausa) de cada provedor são **NEEDS VALIDATION** na documentação oficial — detalhados em `13-subscription-billing.md`.
- Máquina de estados interna (`Trialing`, `Active`, `PastDue`, `Suspended`, `Canceled`, `Expired`) é independente dos estados do provedor.
