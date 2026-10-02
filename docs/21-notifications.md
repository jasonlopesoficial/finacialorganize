# 21 — Notificações

> Status: proposta (2026-10-01). Relacionados: [13-subscription-billing §13](13-subscription-billing.md), [12-lgpd](12-lgpd.md) (consentimento de marketing), ADR-009 (jobs).

## 1. Objetivos

- Avisar o usuário **antes** do problema (conta vencendo, saldo futuro negativo), não só depois.
- Evitar fadiga: deduplicar, agrupar, respeitar horário silencioso e preferências.
- Notificações financeiras são **derivadas de dados reais** do workspace e citam a origem ("Conta de energia, R$ 210,00, vence amanhã").

## 2. Canais

| Canal | Fase | Observações |
|---|---|---|
| In-app (centro de notificações + badge + `SfToast` para eventos em tempo real no circuito ativo) | MVP | Persistidas na tabela `notification`; retenção 90 dias. |
| E-mail | MVP | Via `IEmailSender` (provedor D8). Templates Razor/HTML com versão texto. |
| Push (PWA/Web Push) | V2 | Exige PWA e consentimento do navegador. |
| WhatsApp | Futuro | Exige provedor oficial (WhatsApp Business Platform) e opt-in explícito — **NEEDS VALIDATION** de regras e custos. |

Abstração: `INotificationChannel { Channel Kind; Task<Result> SendAsync(NotificationMessage, CancellationToken) }` com implementações `InAppChannel`, `EmailChannel`.

## 3. Modelo

```mermaid
erDiagram
    USER ||--o{ NOTIFICATION_PREFERENCE : "define"
    USER ||--o{ NOTIFICATION : "recebe"
    WORKSPACE ||--o{ NOTIFICATION : "contexto"
    NOTIFICATION ||--o{ NOTIFICATION_DELIVERY : "entregas"

    NOTIFICATION_PREFERENCE {
        uuid id PK
        uuid user_id FK
        uuid workspace_id FK "nulo = global"
        text notification_type
        boolean in_app_enabled
        boolean email_enabled
        time quiet_hours_start
        time quiet_hours_end
        text digest_mode
    }
    NOTIFICATION {
        uuid id PK
        uuid user_id FK
        uuid workspace_id FK
        text notification_type
        text severity
        text title
        text body
        jsonb data
        text dedup_key
        timestamptz created_at
        timestamptz read_at
        timestamptz expires_at
    }
    NOTIFICATION_DELIVERY {
        uuid id PK
        uuid notification_id FK
        text channel
        text status
        int attempts
        text provider_message_id
        timestamptz scheduled_for
        timestamptz sent_at
        text last_error
    }
```

- `UNIQUE (user_id, dedup_key)` em `notification` → mesma notificação não é criada duas vezes (ex.: `bill-due:{transactionId}:{dueDate}:D-1`).
- Preferências são **por usuário** (com override opcional por workspace), pois cada membro de um workspace familiar decide o que recebe.
- `digest_mode`: `Immediate` | `DailyDigest` (agrupa notificações de baixa severidade num e-mail diário).

## 4. Classes de notificação e opt-out

| Classe | Exemplos | Opt-out |
|---|---|---|
| **Transacional obrigatória** (segurança e cobrança) | VerifyEmail, PasswordReset, alterações de segurança, todas de billing | **Não** permite opt-out (necessárias à execução do contrato e à segurança). |
| **Serviço financeiro** | Conta vencendo, fatura fechando, orçamento, saldo futuro negativo, meta atrasada | Opt-out por tipo e canal. In-app ligado por padrão; e-mail ligado por padrão só para severidade alta. |
| **Produto/engajamento** | Dicas, novidades, relatório mensal | Opt-out; e-mail **desligado por padrão** se for marketing (consentimento `Marketing` — [12-lgpd §6](12-lgpd.md)). |

## 5. Catálogo — notificações financeiras (§44)

| Tipo (`notification_type`) | Gatilho | Destinatários | Canal padrão | Frequência / dedup | Severidade |
|---|---|---|---|---|---|
| `BillDueSoon` | Transação `Pending` (despesa) com vencimento em D-3 e D-1 | Owner, Admin, Member (configurável) | In-app; e-mail em D-1 | 1 por transação por marco (`D-3`, `D-1`) | Média |
| `BillOverdue` | Transação `Pending` com vencimento = ontem | Owner, Admin | In-app + e-mail | 1 vez (D+1) | Alta |
| `CardInvoiceClosing` | Fatura do cartão fecha em D-2 | Owner, Admin, Member | In-app | 1 por fatura | Baixa |
| `CardInvoiceDue` | Fatura fechada vence em D-3 / D-1 | Owner, Admin | In-app; e-mail em D-1 | 1 por fatura por marco | Média |
| `BudgetThresholdReached` | Realizado atinge 70%, 80%, 90%, 100% do orçado (categoria/subcategoria/mês) | Membros com permissão de leitura que não desativaram | In-app; e-mail apenas 100% | 1 por item de orçamento por limiar por mês | Baixa→Alta (100%) |
| `FutureNegativeBalance` | `CashFlowEngine` projeta saldo consolidado < 0 nos próximos 30 dias | Owner, Admin | In-app + e-mail | 1 por data projetada; reemitir só se a data ou o valor mudar > 10% | Alta |
| `GoalBehindSchedule` | Meta com contribuição acumulada abaixo do necessário para a data-alvo (fim do mês) | Owner, Admin, Member | In-app | 1 por meta por mês | Baixa |
| `GoalCompleted` | Meta atingiu valor alvo | Todos | In-app | 1 por meta | Informativa |
| `DebtPaidOff` | Dívida quitada | Todos | In-app | 1 por dívida | Informativa |
| `RecurringNotMaterialized` | Recorrente esperada não lançada/confirmada após vencimento | Owner, Admin | In-app | 1 por ocorrência | Baixa |
| `ImportCompleted` | Lote de importação concluído (com itens para revisar) | Quem importou | In-app | 1 por lote | Informativa |
| `BankConsentExpiring` (V2) | Consentimento Open Finance expira em 7 dias | Owner, Admin | In-app + e-mail | 1 por consentimento | Média |
| `BankSyncFailed` (V2) | Sincronização falhou N vezes | Owner, Admin | In-app | 1 por conexão por dia | Média |
| `MemberJoined` / `MemberRemoved` / `RoleChanged` | Eventos de workspace | Owner + afetado | In-app; e-mail ao afetado | Por evento | Informativa |

Regras de conteúdo: valores formatados em BRL (pt-BR), data relativa + absoluta, link direto para a tela de ação ("Pagar", "Ver projeção", "Ajustar orçamento"). `FutureNegativeBalance` sempre inclui **o evento que provoca** o déficit (requisito §19 do produto) e o texto "projeção baseada nos lançamentos e recorrências cadastrados" (sem prometer resultado).

## 6. Catálogo — e-mails do SaaS (§45)

| Template | Gatilho | Classe | Observação |
|---|---|---|---|
| `Welcome` | E-mail confirmado | Transacional | Próximos passos do onboarding |
| `VerifyEmail` | Cadastro / troca de e-mail | Transacional obrigatória | Link expira (24 h) |
| `PasswordReset` | Solicitação | Transacional obrigatória | Expira em 1 h; resposta neutra se e-mail não existir |
| `SecurityAlert` | Troca de senha/e-mail, 2FA alterado, login de novo dispositivo (V1) | Transacional obrigatória | Inclui "não foi você?" |
| `Invitation` | Convite para workspace | Transacional | Expira em 7 dias; explica visibilidade dos dados ([12-lgpd §8](12-lgpd.md)) |
| `TrialStarted` | → Trialing | Obrigatória (billing) | Data da primeira cobrança e valor |
| `TrialEnding7Days` / `3Days` / `1Day` | Job diário sobre `TrialEndsAt` | Obrigatória (billing) | Valor, data, como cancelar |
| `SubscriptionActivated` | Trialing → Active | Obrigatória (billing) | — |
| `PaymentApproved` | Cobrança aprovada | Obrigatória (billing) | Sem dados do cartão além de bandeira/últimos 4 |
| `PaymentFailed` | Cobrança recusada | Obrigatória (billing) | Link para atualizar cartão; prazo de tolerância |
| `SubscriptionSuspended` | → Suspended | Obrigatória (billing) | O que fica bloqueado; exportação disponível |
| `SubscriptionCanceled` | → Canceled | Obrigatória (billing) | Data de fim do acesso; como reativar |
| `DataExportReady` | `ExportMyData` concluído | Transacional | Link autenticado, expira em 7 dias |
| `AccountDeletionScheduled` | `DeleteMyAccount` | Transacional obrigatória | Link para cancelar a exclusão (30 dias) |

Todos os e-mails: remetente consistente, rodapé com identificação da empresa e link de preferências (exceto obrigatórios, que indicam por que não há opt-out), sem dados financeiros detalhados no corpo além do mínimo necessário (e-mail não é canal seguro).

## 7. Arquitetura de geração e envio

```mermaid
flowchart TB
    subgraph Gatilhos
        E1["Eventos de domínio (outbox)<br/>GoalCompleted, PaymentFailed..."]
        E2["Jobs agendados<br/>NotificationSchedulerJob (diário/horário)"]
    end
    E1 --> NS["NotificationService<br/>resolve destinatários + preferências"]
    E2 --> NS
    NS -->|"dedup_key único"| DB[("notification + notification_delivery")]
    DB --> D["NotificationDispatchJob<br/>respeita quiet hours / digest"]
    D --> IA["InAppChannel<br/>(+ SfToast se circuito ativo)"]
    D --> EM["EmailChannel → IEmailSender"]
    EM -->|"falha"| R["Retry exponencial → Failed + alerta"]
```

- **Event-driven**: eventos de domínio relevantes gravados no outbox na mesma transação da mudança; handler cria a notificação.
- **Agendado**: `NotificationSchedulerJob` roda por workspace no fuso do workspace (padrão `America/Sao_Paulo`) às 07:00 locais (proposta) para vencimentos, faturas, metas e projeção de saldo negativo (usa `CashFlowEngine`). Jobs com `TimeProvider` (testáveis).
- **Despacho**: `NotificationDispatchJob` processa `notification_delivery` pendentes com `scheduled_for <= now`.
- In-app em tempo real: o circuito Blazor ativo do usuário é notificado via serviço em memória por instância (sem SignalR adicional). Com múltiplas instâncias, a notificação persiste e aparece no próximo refresh/polling leve do centro de notificações (60 s); backplane só se justificar (não usar Redis no MVP).

## 8. Horário silencioso e fuso

- "Agora" e "hoje" sempre no fuso do **workspace** (`Workspace.TimeZone`); preferências de horário silencioso no fuso do **usuário** (padrão = fuso do workspace).
- Horário silencioso padrão: 22:00–07:00 para e-mails **não obrigatórios**; entregas caem em `scheduled_for` = fim do período silencioso.
- Notificações obrigatórias de segurança (PasswordReset, VerifyEmail) ignoram horário silencioso; billing respeita (exceto PaymentFailed, que é enviado imediatamente — proposta).

## 9. Deduplicação e limites

- `dedup_key` determinístico por tipo (ex.: `budget-threshold:{budgetItemId}:{yyyy-MM}:{80}`).
- Teto por usuário: máx. 5 e-mails não obrigatórios/dia; excedente vai para o digest diário.
- Ao ser resolvido o motivo (conta paga antes de D-1), notificações agendadas pendentes são canceladas (`status = Canceled`).

## 10. Testes

- Geração por gatilho com `TimeProvider` falso (D-3, D-1, virada de mês, fuso).
- Dedup: execução repetida do job não duplica.
- Preferências e opt-out por tipo/canal; obrigatórios sem opt-out.
- Horário silencioso e digest.
- Destinatários por papel e por workspace (membro sem acesso não recebe).
