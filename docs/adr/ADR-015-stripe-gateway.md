# ADR-015 — Stripe como gateway de pagamento inicial (D1)

- **Status:** Aceito
- **Data:** 2026-10-03
- **Decisão de:** responsável pelo produto
- **Relacionados:** ADR-007 (abstração de pagamento), `docs/13-subscription-billing.md`

## Context
O MVP-β precisa cobrar a assinatura de R$ 19,90/mês com teste grátis de 30 dias condicionado a cartão. A comparação Mercado Pago × Stripe (`13-subscription-billing.md` §12) foi atualizada com as tarifas vigentes em 2026-10-03:

| | Mercado Pago | Stripe |
|---|---|---|
| Crédito nacional | ~3,99% (recebimento em 30 dias) a ~4,98% (na hora) — fontes de terceiros, NEEDS VALIDATION no painel | 3,99% + R$ 0,39 por transação + 0,7% do volume no Billing ([stripe.com/br/pricing](https://stripe.com/br/pricing)) |
| Custo por cobrança de R$ 19,90 | ~R$ 0,79 a R$ 0,99 | ~R$ 1,32 (6,6%) |

## Decision
**Stripe** é o primeiro adaptador real (`StripePaymentGateway`) por trás de `IPaymentGateway`.

- Tokenização no navegador com Stripe.js / Payment Element e **SetupIntent**; o servidor recebe só o id do PaymentMethod (escopo PCI reduzido, CLAUDE.md §6).
- Recorrência e retentativas gerenciadas pelo Stripe Billing (Subscription com teste em **dias**: atende os 30 dias exatos).
- Webhooks assinados (`Stripe-Signature`) verificados com o SDK oficial `Stripe.net`, entrando no inbox idempotente já existente.
- `card.fingerprint` alimenta a regra "um teste grátis por cartão" (anti-abuso, §10).
- O `FakePaymentGateway` continua para desenvolvimento e testes; Mercado Pago fica como segundo adaptador possível pela mesma porta.

## Alternatives
| Opção | Por que não agora |
|---|---|
| Mercado Pago | Custo menor por cobrança e marca mais conhecida, mas teste grátis em meses ("1 mês" ≠ 30 dias), webhook que só notifica e exige consulta, SDK .NET com manutenção a confirmar |
| Os dois desde o início | Dobra o trabalho de integração, homologação e suporte antes de haver clientes |

## Consequences
- Custo de cobrança maior por assinante (~R$ 0,50 a mais por mês que o Mercado Pago nas tarifas atuais). Reavaliar com volume: a porta permite somar o Mercado Pago depois.
- Pix recorrente não entra no MVP (no Stripe Brasil o Pix é por convite e não é meio de assinatura) — NEEDS VALIDATION ao revisitar.
- Validar em modo de teste antes de implementar o fluxo final: API de teste grátis vigente (Trial Offer × `trial_period_days`), comportamento de cartão recusado no fim do teste, eventos usados (`customer.subscription.*`, `invoice.paid`, `invoice.payment_failed`), Customer Portal para troca de cartão e cancelamento.
- Chaves (`STRIPE_SECRET_KEY`, `STRIPE_PUBLISHABLE_KEY`, `STRIPE_WEBHOOK_SECRET`) só por variável de ambiente; nunca no repositório.
