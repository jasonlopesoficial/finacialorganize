# 13 — Assinatura e Cobrança (Subscription & Billing)

> Status: proposta (2026-10-01). Decisões relacionadas: D1 (gateway), D2 (unidade de cobrança = Workspace), D4 (recorrência gerenciada pelo gateway) em [ANALYSIS](ANALYSIS.md); ADR-007 (abstração de pagamento).
> Regra de ouro: **o backend é a única fonte da verdade do estado da assinatura**, atualizado por webhooks verificados e reconciliação periódica. O front-end nunca decide acesso.

## 1. Produto comercial

| Item | Valor |
|---|---|
| Plano | Único, mensal — R$ 19,90 (`PlanCode = "standard-monthly-brl"`) |
| Unidade de cobrança | **Workspace** (pagador = Owner). Membros convidados não pagam (D2). |
| Trial | 30 dias, **exige meio de pagamento válido** (cartão de crédito tokenizado) |
| Primeira cobrança | No fim do trial (dia 31) |
| Cancelamento | A qualquer momento; acesso até o fim do período já pago (ou do trial) |
| Reembolso | Política a definir (**NEEDS DECISION** + revisão jurídica: direito de arrependimento do CDC art. 49 em contratação online — NEEDS LEGAL VALIDATION) |
| Plano Familiar | Mesmo preço no lançamento, até 6 membros (D10 — proposta) |

## 2. Abstração `IPaymentGateway`

Interface na **Application** (porta); adaptadores na **Infrastructure** (`MercadoPagoPaymentGateway`, `StripePaymentGateway`, `FakePaymentGateway` para dev/testes).

```csharp
public interface IPaymentGateway
{
    PaymentProvider Provider { get; }

    Task<Result<GatewayCustomer>> CreateCustomerAsync(CreateCustomerRequest request, CancellationToken ct);

    // Recebe token gerado no front-end pelo SDK do gateway. Nunca recebe PAN/CVV.
    Task<Result<GatewayPaymentMethod>> AttachPaymentMethodAsync(AttachPaymentMethodRequest request, CancellationToken ct);

    Task<Result<GatewaySubscription>> CreateSubscriptionAsync(CreateSubscriptionRequest request, CancellationToken ct); // inclui TrialDays
    Task<Result<GatewaySubscription>> GetSubscriptionAsync(string externalSubscriptionId, CancellationToken ct);
    Task<Result<GatewaySubscription>> CancelSubscriptionAsync(string externalSubscriptionId, CancelMode mode, CancellationToken ct); // Immediately | AtPeriodEnd
    Task<Result<GatewaySubscription>> PauseSubscriptionAsync(string externalSubscriptionId, CancellationToken ct);
    Task<Result<GatewaySubscription>> ResumeSubscriptionAsync(string externalSubscriptionId, CancellationToken ct);
    Task<Result<GatewayPaymentMethod>> UpdatePaymentMethodAsync(string externalSubscriptionId, string paymentMethodToken, CancellationToken ct);

    // Verifica assinatura criptográfica e normaliza para evento canônico. Não altera estado.
    Result<GatewayWebhookEvent> ParseAndVerifyWebhook(WebhookRequest request);
}
```

Regras da abstração:
- Tipos de retorno são **canônicos** (`GatewaySubscriptionStatus`, `GatewayEventType`), nunca DTOs do provedor.
- `GatewayWebhookEvent { Provider, ExternalEventId, EventType, ExternalSubscriptionId?, ExternalPaymentId?, OccurredAt, RawPayloadRef }`.
- Quando o webhook do provedor só traz um id (caso do Mercado Pago, que notifica o recurso e exige consulta), o adaptador consulta o recurso (`GetSubscriptionAsync`/pagamento) **no processamento assíncrono**, não na recepção.
- Toda chamada mutável envia **chave de idempotência** quando o provedor suporta (Mercado Pago: header `X-Idempotency-Key`; Stripe: header `Idempotency-Key`).
- `CancelMode.AtPeriodEnd` pode não existir nativamente em todos os provedores: o adaptador emula (agenda cancelamento para `CurrentPeriodEnd` via job) — documentar por adaptador.

## 3. Modelo de dados

```mermaid
erDiagram
    WORKSPACE ||--o| SUBSCRIPTION : "possui"
    SUBSCRIPTION ||--o{ PAYMENT : "gera"
    SUBSCRIPTION ||--o{ SUBSCRIPTION_STATUS_HISTORY : "registra"
    BILLING_CUSTOMER ||--o{ SUBSCRIPTION : "paga"
    BILLING_CUSTOMER ||--o{ BILLING_PAYMENT_METHOD : "tem"
    PAYMENT_EVENT }o--o| SUBSCRIPTION : "refere"

    BILLING_CUSTOMER {
        uuid id PK
        uuid user_id FK
        text provider
        text external_customer_id
    }
    BILLING_PAYMENT_METHOD {
        uuid id PK
        uuid billing_customer_id FK
        text external_payment_method_id
        text brand
        text last4
        smallint exp_month
        smallint exp_year
        text fingerprint_hash
        boolean is_default
    }
    SUBSCRIPTION {
        uuid id PK
        uuid workspace_id FK
        uuid billing_customer_id FK
        text provider
        text external_subscription_id
        text plan_code
        numeric price_amount
        text currency
        text status
        timestamptz trial_started_at
        timestamptz trial_ends_at
        timestamptz subscription_started_at
        timestamptz current_period_end
        timestamptz next_billing_at
        timestamptz past_due_since
        timestamptz suspended_at
        timestamptz cancel_requested_at
        timestamptz canceled_at
        timestamptz expired_at
        int failed_payment_count
        int xmin
    }
    PAYMENT {
        uuid id PK
        uuid subscription_id FK
        text external_payment_id
        numeric amount
        text currency
        text status
        text failure_code
        timestamptz attempted_at
        timestamptz paid_at
    }
    PAYMENT_EVENT {
        uuid id PK
        text provider
        text external_event_id
        text event_type
        jsonb payload
        text processing_status
        int attempts
        timestamptz received_at
        timestamptz processed_at
        text last_error
    }
    SUBSCRIPTION_STATUS_HISTORY {
        uuid id PK
        uuid subscription_id FK
        text from_status
        text to_status
        text trigger
        uuid payment_event_id
        timestamptz occurred_at
    }
```

Restrições:
- `UNIQUE (provider, external_event_id)` em `payment_event` → **idempotência** de webhooks.
- `UNIQUE (provider, external_subscription_id)` em `subscription`; `UNIQUE (provider, external_payment_id)` em `payment`.
- Um workspace tem no máximo uma assinatura **não terminal** (índice único parcial `WHERE status NOT IN ('Canceled','Expired')`).
- `price_amount numeric(19,4)`, `CHECK (price_amount > 0)`.
- `fingerprint_hash`: hash HMAC do fingerprint do cartão quando o provedor fornece um (Stripe fornece `card.fingerprint`; Mercado Pago — **NEEDS VALIDATION**). Usado para anti-abuso de trial (§10).
- `subscription` **não** carrega `IWorkspaceOwned` no sentido de dados financeiros do usuário, mas carrega `workspace_id` e só é visível ao Owner.

## 4. Máquina de estados

```mermaid
stateDiagram-v2
    [*] --> Trialing : TrialStarted (cartão validado + assinatura criada no gateway)
    Trialing --> Active : Primeira cobrança aprovada
    Trialing --> PastDue : Primeira cobrança recusada
    Trialing --> Canceled : Usuário cancela durante o trial
    Active --> PastDue : Cobrança recusada
    PastDue --> Active : Cobrança aprovada (retry ou novo cartão)
    PastDue --> Suspended : Tolerância esgotada (D+7 proposto)
    Suspended --> Active : Pagamento aprovado
    Suspended --> Expired : 30 dias suspensa sem pagamento (proposto)
    Active --> Canceled : Usuário cancela (efeito no fim do período)
    PastDue --> Canceled : Usuário cancela
    Suspended --> Canceled : Usuário cancela
    Canceled --> Expired : Fim do período pago / trial
    Active --> Suspended : Gateway pausou ou chargeback
    Expired --> Active : Reassinatura com cobrança imediata
    Canceled --> Active : Reativação antes do fim do período
    Expired --> [*]
```

> Não existe transição `Expired → Trialing`: um trial por pessoa/cartão. Reassinatura gera cobrança imediata.

### 4.1 Tabela de transições

| De | Para | Gatilho | Origem | Efeitos |
|---|---|---|---|---|
| — | Trialing | Assinatura criada no gateway com trial e cartão validado | Comando `StartTrial` + confirmação do gateway | `TrialStartedAt`, `TrialEndsAt = +30d`, `NextBillingAt = TrialEndsAt`; e-mail `TrialStarted`; evento `TrialStarted` |
| Trialing | Active | `PaymentApproved` da 1ª cobrança | Webhook | `SubscriptionStartedAt`, `CurrentPeriodEnd`, `NextBillingAt`; e-mails `SubscriptionActivated`, `PaymentApproved` |
| Trialing / Active | PastDue | `PaymentRejected` | Webhook | `PastDueSince`, `FailedPaymentCount++`; e-mail `PaymentFailed`; notificação in-app |
| PastDue | Active | `PaymentApproved` | Webhook | Zera `FailedPaymentCount`, `PastDueSince = null`; e-mail `PaymentApproved` |
| PastDue | Suspended | Tolerância esgotada | Job `DunningJob` | `SuspendedAt`; e-mail `SubscriptionSuspended`; acesso somente leitura |
| Suspended | Active | `PaymentApproved` | Webhook | Restaura acesso |
| Suspended | Expired | 30 dias em Suspended | Job | `ExpiredAt`; cancela no gateway se ainda ativa lá |
| Active / PastDue / Suspended / Trialing | Canceled | Usuário cancela ou `SubscriptionCanceled` do gateway | Comando / Webhook | `CancelRequestedAt`, `CanceledAt`; cancela no gateway; e-mail `SubscriptionCanceled`; acesso até `CurrentPeriodEnd` (ou `TrialEndsAt`) |
| Canceled | Active | Reativação antes de `CurrentPeriodEnd` | Comando | Requer recriar/retomar assinatura no gateway (comportamento por provedor — NEEDS VALIDATION) |
| Canceled | Expired | Chegou `CurrentPeriodEnd`/`TrialEndsAt` | Job | `ExpiredAt` |
| Active | Suspended | `SubscriptionPaused` do gateway ou chargeback | Webhook | Igual a suspensão |
| Suspended | Active | `SubscriptionResumed` + pagamento em dia | Webhook | — |
| qualquer | (mesmo) | `PaymentMethodUpdated` | Webhook / Comando | Atualiza `billing_payment_method`; se PastDue, solicita nova tentativa ao gateway quando suportado |

Regras:
- Transições são métodos do aggregate `Subscription` (`Activate`, `MarkPastDue`, `Suspend`, ...) que validam a origem e retornam `Result`; transição inválida → `Error.Conflict` e evento registrado como `Ignored` (não falha o webhook).
- **Eventos fora de ordem**: cada evento carrega `OccurredAt`; não regredir estado com evento mais antigo que a última transição. Em dúvida, o processamento consulta o estado atual no gateway (`GetSubscriptionAsync`) e aplica o estado canônico (gateway como desempate para status de cobrança; aplicação como dona de regras de acesso).
- Toda transição grava `subscription_status_history` e `AuditLog`.

## 5. Regras de acesso por estado

| Estado | Acesso ao produto | Banner/aviso |
|---|---|---|
| Trialing | Total | Dias restantes do trial (a partir de D-7) |
| Active | Total | — |
| PastDue | **Total** (tolerância) | Banner persistente "Pagamento recusado — atualize seu cartão" (apenas Owner vê ação; demais membros veem aviso neutro) |
| Suspended | **Somente leitura** + exportação de dados + atualização de pagamento | Bloqueio de criação/edição com CTA para regularizar |
| Canceled (antes do fim do período) | Total até `CurrentPeriodEnd` | "Sua assinatura termina em dd/mm" + reativar |
| Expired | **Bloqueado**, exceto: login, página de assinatura, `ExportMyData`, `DeleteMyAccount` | Tela de reassinatura |

Implementação: `SubscriptionAccessPolicy` (authorization requirement) avaliado nos handlers de escrita (`RequiresWritableSubscription`) e no layout Blazor. Estado lido do banco (com cache curto em memória por circuito, invalidado por evento de transição). Dados de workspace `Expired` são mantidos por **180 dias** (proposta, NEEDS DECISION) e então expurgados após aviso por e-mail com 30 e 7 dias de antecedência.

## 6. Dunning (proposta — NEEDS DECISION de produto)

O próprio gateway faz retentativas (o Mercado Pago documenta retentativas da cobrança recorrente em uma janela de dias — ver §11; Stripe tem "Smart Retries" configuráveis). A aplicação **não** dispara cobranças por conta própria; ela orquestra comunicação e acesso:

| Dia | Ação |
|---|---|
| D0 (falha) | Estado → PastDue. E-mail `PaymentFailed` + notificação in-app ao Owner com link para atualizar cartão. |
| D+3 | Lembrete por e-mail (se ainda PastDue). |
| D+7 | Estado → **Suspended** (somente leitura). E-mail `SubscriptionSuspended`. |
| D+14 | Lembrete final. |
| D+37 (30 dias em Suspended) | Estado → **Expired**; cancela no gateway se ainda ativa. |

Parâmetros em configuração (`BillingOptions.GracePeriodDays = 7`, `SuspendedToExpiredDays = 30`). Ajustar para não conflitar com a política de retentativa do gateway (ex.: se o gateway cancelar a assinatura após N falhas, a aplicação recebe `SubscriptionCanceled` e aplica Canceled/Expired). **NEEDS VALIDATION** em sandbox.

## 7. Webhooks

### 7.1 Recepção (síncrona, rápida)

Endpoint: `POST /webhooks/payments/{provider}` (fora de `/api/v1`; sem cookie; sem antiforgery; rate limited).

1. Ler corpo bruto (necessário para verificação de assinatura).
2. `ParseAndVerifyWebhook`:
   - **Mercado Pago**: header `x-signature` (formato `ts=...,v1=...`) e `x-request-id`; manifesto `id:<data.id>;request-id:<x-request-id>;ts:<ts>;`; HMAC-SHA256 com a chave secreta do webhook configurada no painel; comparar `v1` em tempo constante. Fonte: documentação de notificações/webhooks do Mercado Pago (URL a confirmar — a página consultada retornou 404; o formato foi corroborado por implementações públicas e discussão no SDK oficial `mercadopago/sdk-nodejs`). **NEEDS VALIDATION** na documentação oficial e em sandbox.
   - **Stripe**: header `Stripe-Signature`, verificação com `EventUtility.ConstructEvent` do SDK `Stripe.net` e o endpoint secret, com tolerância de timestamp. Fonte: https://docs.stripe.com/webhooks
   - Falha → **401**, sem gravar evento (logar metadado e IP).
3. `INSERT ... ON CONFLICT (provider, external_event_id) DO NOTHING` em `payment_event` com `processing_status = Pending`.
4. Responder **200** imediatamente (antes de qualquer processamento de negócio). Evento duplicado também responde 200.
5. Enfileirar job `ProcessPaymentEventJob(paymentEventId)` (via outbox/Hangfire).

### 7.2 Processamento (assíncrono, idempotente)

1. Carregar evento com lock (`SELECT ... FOR UPDATE SKIP LOCKED`) ou status otimista.
2. Se `Processed`/`Ignored` → sair (idempotência).
3. Buscar estado atual do recurso no gateway quando o evento é só notificação (Mercado Pago).
4. Aplicar transição no aggregate `Subscription` / registrar `Payment`.
5. Gravar `subscription_status_history`, `AuditLog`, mensagens de outbox (e-mails) **na mesma transação**.
6. Marcar evento `Processed` (ou `Ignored` com motivo).
7. Falha técnica → `attempts++`, retry exponencial (Hangfire); após N tentativas → `Failed` + alerta + visível no painel admin para reprocessamento manual.

Eventos canônicos tratados: `PaymentApproved`, `PaymentRejected`, `SubscriptionCreated`, `SubscriptionCanceled`, `SubscriptionPaused`, `SubscriptionResumed`, `PaymentMethodUpdated`, `ChargebackOpened` (futuro), `Unknown` (armazenado e ignorado).

Mapeamento por provedor (a validar em sandbox):

| Canônico | Mercado Pago (tópico) | Stripe (evento) |
|---|---|---|
| SubscriptionCreated/Canceled/Paused/Resumed | `subscription_preapproval` + consulta do `status` (`authorized`, `paused`, `cancelled`, `pending`) | `customer.subscription.created/deleted/paused/resumed/updated` |
| PaymentApproved/Rejected (recorrência) | `subscription_authorized_payment` + consulta do pagamento | `invoice.paid` / `invoice.payment_failed` |
| TrialWillEnd | (não identificado — usar job próprio) | `customer.subscription.trial_will_end` (padrão 3 dias antes) |
| PaymentMethodUpdated | (não identificado — resultado do `PUT /preapproval/{id}`) | `payment_method.attached` / `customer.subscription.updated` |

### 7.3 Reconciliação periódica

Job `SubscriptionReconciliationJob` (diário, e horário para assinaturas `PastDue`/em fim de trial):
- Para cada assinatura não terminal, `GetSubscriptionAsync` e comparar com o estado local.
- Divergência → aplicar transição canônica com `trigger = Reconciliation` e alertar (webhook perdido).
- Também verifica `payment_event` em `Pending` há mais de 15 min (fila travada).

## 8. Fluxos

### 8.1 Subscription Flow (cadastro → trial)

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuário
    participant B as Navegador (Blazor + SDK do gateway)
    participant App as FinancialApp (servidor)
    participant GW as Gateway de pagamento
    participant DB as PostgreSQL

    U->>App: Cadastro (e-mail, senha) + confirma e-mail
    U->>App: Escolhe Individual/Familiar + onboarding básico + aceita termos
    App->>DB: Cria Workspace (sem assinatura ainda)
    U->>B: Informa dados do cartão no componente do gateway
    B->>GW: Tokeniza cartão (dados nunca passam pelo App)
    GW-->>B: card token (uso único)
    B->>App: StartTrial(workspaceId, cardToken)
    App->>GW: CreateCustomer (idempotency key)
    App->>GW: CreateSubscription(plano, trial 30 dias, cardToken)
    GW->>GW: Valida cartão (cobrança mínima estornada ou verificação — depende do provedor)
    alt cartão válido
        GW-->>App: Subscription criada (id, status)
        App->>DB: Subscription=Trialing, PaymentMethod(brand,last4,exp), AuditLog, Outbox(TrialStarted)
        App-->>B: Sucesso → Dashboard com onboarding
    else cartão recusado
        GW-->>App: Erro de validação
        App-->>B: Mensagem amigável + tentar outro cartão
    end
    Note over GW,App: Webhooks subsequentes confirmam o estado (seção 7)
```

### 8.2 Payment Webhook Flow

```mermaid
sequenceDiagram
    autonumber
    participant GW as Gateway
    participant WH as Endpoint /webhooks/payments/{provider}
    participant DB as PostgreSQL
    participant J as Job ProcessPaymentEvent
    participant S as Aggregate Subscription
    participant M as Outbox / E-mail

    GW->>WH: POST evento (headers de assinatura)
    WH->>WH: Verifica HMAC/assinatura
    alt assinatura inválida
        WH-->>GW: 401
    else válida
        WH->>DB: INSERT payment_event ON CONFLICT DO NOTHING
        WH-->>GW: 200 OK
        WH->>J: Enfileira (se inserido)
    end
    J->>DB: Carrega evento (lock)
    alt já processado
        J-->>J: Encerra (idempotente)
    else pendente
        J->>GW: GET recurso (quando necessário)
        J->>S: Aplica transição
        S-->>J: Result (ok / conflito)
        J->>DB: Subscription + histórico + AuditLog + Outbox (mesma transação)
        J->>DB: Evento = Processed | Ignored
        M->>M: Envia e-mail (PaymentApproved / PaymentFailed ...)
    end
```

## 9. Tokenização no front-end

### Mercado Pago (candidato principal)
- **Card Payment Brick** (Checkout Bricks) ou **MercadoPago.js** (Core Methods/CardForm) geram um **card token** no navegador; o servidor recebe apenas o token.
- O card token é de **uso único e expira em 7 dias** (documentação "Geração do card token" de assinaturas).
- O token é usado no `card_token_id` da criação da assinatura (`POST /preapproval`) e na troca de cartão (`PUT /preapproval/{id}`).
- Integração em Blazor: componente wrapper com JS interop isolado (`IJSObjectReference`), carregando o SDK do domínio oficial (CSP — [11-security §9](11-security.md)). O componente expõe só `OnTokenized(string token, string brand, string last4)`.

### Stripe (alternativa)
- **Stripe Elements / Payment Element** + **SetupIntent** para salvar o método de pagamento; assinatura com trial gratuito. Atenção: a documentação atual (API `2026-09-30.endive`) introduz a API **Trial Offer** e informa que ofertas de trial e o parâmetro legado `trial_end` não podem ser usados juntos; o caminho legado com `trial_period_days`/`trial_end` ainda é referenciado para Checkout. **NEEDS VALIDATION** de qual caminho adotar se Stripe for escolhido.
- Fonte: https://docs.stripe.com/billing/subscriptions/trials

## 10. Validação do cartão no trial e anti-abuso

| Aspecto | Mercado Pago | Stripe |
|---|---|---|
| Validação do cartão | Na assinatura **sem plano associado** com pagamento autorizado, a documentação afirma: "Para comprovar a validade do cartão, realizamos um pagamento com um valor mínimo. Se o pagamento obter sucesso, procedemos com a realização da devolução desse pagamento." Para assinatura **com plano** e `free_trial`, comportamento **NEEDS VALIDATION** em sandbox. | SetupIntent realiza verificação/autenticação do cartão quando aplicável (3DS); detalhes por emissor — NEEDS VALIDATION. |
| Fingerprint do cartão | NEEDS VALIDATION | `card.fingerprint` disponível no PaymentMethod |

Regras anti-abuso propostas:
1. Um trial por **usuário** (Owner) — nunca reiniciar trial em `Expired`.
2. Um trial por **cartão** (fingerprint hash, quando disponível).
3. Um trial por **CPF** se o CPF for coletado (D? — coleta pendente; ver [12-lgpd](12-lgpd.md)).
4. Limite de workspaces em trial por usuário: 1 simultâneo.
5. Rate limiting no cadastro e na tentativa de cartão (5 tentativas/h por usuário).
6. Bloqueio de e-mails descartáveis (lista) — opcional, NEEDS DECISION.

## 11. Mercado Pago — o que foi confirmado na documentação oficial

| Item | Confirmado | Fonte |
|---|---|---|
| Assinaturas com plano associado (`/preapproval_plan`) e sem plano (`/preapproval`) | Sim | https://www.mercadopago.com.br/developers/pt/docs/subscriptions/overview |
| `free_trial { frequency, frequency_type }` no **plano** | Sim | https://www.mercadopago.com.br/developers/pt/docs/subscriptions/integration-configuration/subscription-associated-plan |
| Assinatura com plano deve ser criada com `card_token_id` e `status: "authorized"` | Sim | idem |
| Campos da assinatura sem plano: `reason`, `payer_email`, `card_token_id`, `back_url`, `status`, `auto_recurring { frequency, frequency_type, start_date, end_date, transaction_amount, currency_id }`, `external_reference` | Sim | https://www.mercadopago.com.br/developers/pt/docs/subscriptions/integration-configuration/subscription-no-associated-plan/authorized-payments |
| Validação do cartão por cobrança mínima estornada (fluxo sem plano) | Sim | idem |
| Retentativas: documentação informa retentativas de cobrança dentro de uma janela de dias e cancelamento após falhas consecutivas (citado como "até 4 tentativas em 10 dias" e "cancelamento após 3 cobranças falhas consecutivas" no resumo obtido) | Parcial — **NEEDS VALIDATION** do texto exato | idem |
| Status `pending`, `authorized`, `paused`, `cancelled` | Sim (grafia `cancelled` × `canceled` — NEEDS VALIDATION) | overview |
| Tópicos `subscription_preapproval` e `subscription_authorized_payment` | Sim | overview |
| `PUT /preapproval/{id}` para alterar `status` (pausar/cancelar) e `card_token_id` (trocar cartão) | Sim (via referência da API) | https://www.mercadopago.com.br/developers/pt/reference/online-payments/subscriptions/update-preapproval/put · https://www.mercadopago.com.br/developers/pt/docs/subscriptions/subscription-management |
| Card token de uso único, expira em 7 dias; header `X-Idempotency-Key` | Sim | https://www.mercadopago.com.br/developers/pt/docs/subscriptions/additional-content/cardtoken |
| Assinatura de webhook `x-signature`/`x-request-id` HMAC-SHA256 | Formato corroborado por terceiros; página oficial não carregou | **NEEDS VALIDATION** |
| Pix como meio de pagamento recorrente em assinaturas | Não verificado | **NEEDS VALIDATION** |
| Prazo máximo de pausa, comportamento de reativação após cancelamento | Não verificado | **NEEDS VALIDATION** |

## 12. Comparativo Mercado Pago × Stripe

| Critério | Mercado Pago | Stripe |
|---|---|---|
| Presença/adoção no Brasil | Forte, marca conhecida pelo consumidor | Opera no Brasil; menor reconhecimento do consumidor final |
| Trial nativo | `free_trial` no plano (`preapproval_plan`) | Trial nativo (Trial Offer API / `trial_end`) |
| Validação de cartão | Cobrança mínima estornada (sem plano); com plano — validar | SetupIntent |
| Webhooks | Notificação do recurso + consulta; HMAC `x-signature` (a validar) | Eventos completos assinados (`Stripe-Signature`), SDK .NET oficial |
| SDK .NET | Existe SDK oficial `mercadopago-sdk-dotnet` — **NEEDS VALIDATION** de manutenção/compatibilidade .NET 10 | `Stripe.net` (oficial, ativo) |
| Dunning | Retentativas automáticas na recorrência | Smart Retries, e-mails, Customer Portal |
| Portal do cliente | Não identificado | Customer Portal |
| Pix recorrente | NEEDS VALIDATION | NEEDS VALIDATION |
| Taxas | Consultar tabela vigente — NEEDS VALIDATION | Consultar tabela vigente — NEEDS VALIDATION |
| Fingerprint de cartão para anti-abuso | NEEDS VALIDATION | Sim |

Fontes: links da §11; https://docs.stripe.com/billing/subscriptions/trials ; https://docs.stripe.com/webhooks

### Recomendação

**Mercado Pago como primeiro adaptador**, por aderência ao público brasileiro e familiaridade do consumidor com a marca no checkout, usando **assinatura com plano associado (`preapproval_plan` com `free_trial` de 1 mês)** — que é o caminho documentado para trial nativo — e o **Card Payment Brick/MercadoPago.js** para tokenização. **Stripe permanece como alternativa** implementável pela mesma abstração caso o sandbox revele bloqueios (validação de cartão no trial, webhooks, dunning).

Observação: `free_trial` em meses (1 mês) pode **não** ser exatamente 30 dias. O requisito "30 dias" deve ser confirmado como "1 mês" ou validado se o provedor aceita frequência em dias. **NEEDS DECISION + NEEDS VALIDATION**.

### Checklist de validação em sandbox (antes de implementar o adaptador real)

1. Criar `preapproval_plan` com `free_trial` e assinatura com `card_token_id`: o cartão é validado no início do trial? Há cobrança de validação?
2. Comportamento com cartão recusado na criação.
3. Sequência e conteúdo dos webhooks no fim do trial (aprovação e recusa).
4. Política exata de retentativas e quando o provedor cancela automaticamente.
5. Verificação de assinatura `x-signature` com a chave do painel.
6. Troca de cartão em assinatura `PastDue` dispara nova tentativa?
7. Pausar/retomar/cancelar via `PUT /preapproval/{id}` e webhooks gerados.
8. Disponibilidade de fingerprint de cartão/identificador para anti-abuso.
9. Exigência de CPF do pagador.
10. Compatibilidade do SDK .NET com .NET 10 (ou uso de `HttpClient` tipado próprio).

## 13. E-mails transacionais do ciclo (ver [21-notifications](21-notifications.md))

| Template | Gatilho | Obrigatório (sem opt-out) |
|---|---|---|
| `TrialStarted` | Trialing | Sim |
| `TrialEnding7Days` / `TrialEnding3Days` / `TrialEnding1Day` | Job diário sobre `TrialEndsAt` | Sim (transparência da cobrança) |
| `SubscriptionActivated` | Trialing → Active | Sim |
| `PaymentApproved` | Cobrança aprovada | Sim |
| `PaymentFailed` | Cobrança recusada | Sim |
| `SubscriptionSuspended` | → Suspended | Sim |
| `SubscriptionCanceled` | → Canceled | Sim |

Os lembretes de fim de trial são exigidos por boas práticas e possivelmente por regras de bandeiras para trials com cobrança automática — **NEEDS VALIDATION**.

## 14. Métricas de billing

| Métrica | Definição |
|---|---|
| `TrialStarted` | Assinaturas que entraram em Trialing no período |
| `TrialConverted` | Trialing → Active (1ª cobrança aprovada) |
| `TrialCanceled` | Trialing → Canceled |
| Trial conversion rate | `TrialConverted / trials encerrados no período` |
| MRR | Σ `price_amount` das assinaturas `Active` + `PastDue` (normalizado mensal) |
| Churn de logo (mensal) | Assinaturas que foram para Canceled/Expired no mês / Active no início do mês |
| Involuntary churn | Expired originadas de PastDue/Suspended |
| Failed payments | Nº e taxa de `PaymentRejected` / tentativas |
| Recovery rate | PastDue → Active / total PastDue |

Calculadas a partir de `subscription_status_history` e `payment` (sem dados financeiros dos usuários). Exibidas no painel admin.

## 15. Testes obrigatórios

- Máquina de estados: todas as transições válidas e inválidas (unitário).
- Idempotência: mesmo evento entregue N vezes → um efeito (integração com PostgreSQL).
- Eventos fora de ordem.
- Assinatura de webhook inválida → 401.
- `SubscriptionAccessPolicy` por estado × operação (leitura/escrita/export).
- Dunning job com `TimeProvider` falso (D0, D+3, D+7, D+37).
- `FakePaymentGateway` cobre todos os cenários para testes E2E sem rede.

## 16. Adaptador Stripe implementado (T-057, ADR-015)

Código: `Infrastructure/Payments/Stripe/StripePaymentGateway.cs` (SDK `Stripe.net` 53.0.0, API `2026-09-30.endive`), front-end `Web/wwwroot/js/stripe-card.js` e `Components/Pages/Billing/CardChooser.razor`. Ativado com `Payments__Provider=Stripe`; a aplicação **não sobe** se faltar alguma das variáveis abaixo.

| Variável | Conteúdo |
|---|---|
| `Payments__Stripe__SecretKey` | Chave secreta (`sk_test_...` em homologação). Só no `.env`/secret manager |
| `Payments__Stripe__PublishableKey` | Chave pública (`pk_test_...`), entregue ao Stripe.js |
| `Payments__Stripe__WebhookSecret` | Segredo do endpoint (`whsec_...`) |
| `Payments__Stripe__PriceId` | Preço recorrente mensal de R$ 19,90 em BRL (`price_...`) |

Fluxo:

1. O navegador carrega o Stripe.js de `js.stripe.com` (nunca empacotado) e monta o **Payment Element** em modo `setup`, `paymentMethodCreation: "manual"`, só cartão. `stripe.createPaymentMethod({ elements })` devolve o id `pm_...`. Número e CVV ficam no iframe da Stripe.
2. `StartTrialHandler`: cria o customer (chave de idempotência por usuário) → recupera o PaymentMethod, **recusa** se já pertence a outro customer, anexa e define como `invoice_settings.default_payment_method` → cria a assinatura com `trial_period_days = 30`, `default_payment_method`, `trial_settings.end_behavior.missing_payment_method = cancel` e chave de idempotência por workspace.
3. Cancelamento pelo cliente: `cancel_at_period_end = true` (acesso até o fim do período, como no domínio). A Stripe envia `customer.subscription.deleted` no fim; o processador ignora a transição repetida.
4. Troca de cartão: anexa o novo PaymentMethod e atualiza o padrão do customer e da assinatura.
5. Erros de cartão (`card_error`) viram `Payment.CardDeclined` sem repassar a mensagem do emissor; demais falhas viram `Payment.GatewayUnavailable` e são registradas sem dados do cartão.

Webhook `POST /webhooks/payments/stripe` (header `Stripe-Signature`, tolerância de 300 s, `EventUtility.ConstructEvent`):

| Evento Stripe | Canônico | Observação |
|---|---|---|
| `invoice.paid` com `amount_paid > 0` | PaymentApproved | Valor em centavos ÷ 100; id do pagamento = id da fatura; assinatura de `parent.subscription_details.subscription` |
| `invoice.paid` com `amount_paid = 0` | Unknown (ignorado) | Fatura de R$ 0,00 do início do período gratuito |
| `invoice.payment_failed` | PaymentRejected | Id do pagamento = `fatura#tentativa`: cada retentativa é registrada |
| `customer.subscription.deleted` | SubscriptionCanceled | |
| `customer.subscription.paused` / `resumed` | SubscriptionPaused / SubscriptionResumed | Resumed ainda não altera estado (§7.2) |

Eventos a assinar no painel: os cinco acima. CSP: com Stripe ativa, `script-src` e `frame-src` liberam `js.stripe.com`, `*.js.stripe.com` (e `hooks.stripe.com` em `frame-src`); `connect-src` libera `api.stripe.com`; `img-src` libera `*.stripe.com`. Sem Stripe, `frame-src 'none'`.

**NEEDS VALIDATION** em modo de teste (T-058): versão nomeada vigente do Stripe.js (usada: `dahlia`); se a API Trial Offer substitui `trial_period_days` para novas integrações (§10); se cartões brasileiros exigem autenticação no fim do teste (o `pending_setup_intent` da assinatura não é tratado ainda); política de retentativas (Smart Retries) × `BillingOptions.GracePeriodDays`; reconciliação periódica (§7.3).
