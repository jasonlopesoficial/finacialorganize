# 08 — Modelo de Domínio

> Modelagem tática (DDD pragmático) do monólito modular. Regras referenciadas por ID estão em `06-business-rules.md`.
> Princípio: aggregates **pequenos**, referência entre aggregates **por Id**, consistência transacional apenas dentro do aggregate; o resto por handlers da Application na mesma transação de banco (monólito) ou por eventos/outbox quando houver efeito assíncrono.

## 1. Mapa de contextos (módulos)

```mermaid
flowchart LR
    IA["Identity & Access"] --> WS["Workspaces"]
    WS --> BIL["Billing"]
    WS --> LED["Ledger<br/>Accounts · Transactions · Categories · Tags"]
    LED --> CRD["Cards<br/>CreditCard · Invoice · InstallmentPlan"]
    LED --> PLN["Planning<br/>Budget · Recurring · Goals"]
    LED --> DBT["Debts<br/>Debt · DebtPlan"]
    LED --> WLT["Wealth<br/>Assets · Liabilities · Snapshots"]
    CRD --> INT["Intelligence<br/>Forecast · Health · Insights"]
    PLN --> INT
    DBT --> INT
    WLT --> INT
    ITG["Integrations<br/>Imports · Open Finance"] --> LED
    INT --> NOT["Notifications"]
    BIL --> NOT
    AUD["Audit"] -.-> IA
    AUD -.-> WS
    AUD -.-> BIL
    AUD -.-> LED
```

| Módulo | Responsabilidade | Tipo |
|---|---|---|
| Identity & Access | Usuário, credenciais, 2FA, sessões, consentimentos, papéis de plataforma | Genérico (ASP.NET Identity) |
| Workspaces | Tenant lógico, membros, papéis, convites | Suporte |
| Billing | Plano, assinatura, meio de pagamento, pagamentos, webhooks | Suporte (integração) |
| Ledger | Contas, transações, categorias, tags, anexos | Core |
| Cards | Cartões, faturas, parcelamentos | Core |
| Planning | Orçamento, recorrências, metas, reserva | Core |
| Debts | Dívidas, pagamentos, planos de quitação | **Core diferencial** |
| Wealth | Ativos, passivos manuais, snapshots patrimoniais | Core |
| Intelligence | Fluxo de caixa, saúde financeira, insights, diagnóstico, plano de recuperação | **Core diferencial** |
| Integrations | Importação de arquivos, categorização, Open Finance | Suporte |
| Notifications | Notificações in-app/e-mail e preferências | Genérico |
| Audit | Trilha de auditoria imutável | Genérico |

Todos os módulos residem nos mesmos 4 projetos (pastas por módulo dentro de cada camada, ex.: `Domain/Debts`, `Application/Debts`, `Infrastructure/Persistence/Configurations/Debts`).

## 2. Building blocks comuns

| Tipo | Descrição |
|---|---|
| `Entity<TId>` | Igualdade por Id; `Guid` v7. |
| `AggregateRoot<TId>` | Mantém lista de `IDomainEvent` coletada no `SaveChanges` e publicada via outbox. |
| `IWorkspaceOwned` | `Guid WorkspaceId { get; }` — obrigatório em toda entidade financeira (filtro global). |
| `IAuditable` | `CreatedAt`, `CreatedByUserId`, `UpdatedAt`, `UpdatedByUserId` (preenchidos por interceptor). |
| `ISoftDeletable` | `IsDeleted`, `DeletedAt`, `DeletedByUserId`. |
| `IDomainEvent` | Record imutável com `OccurredAt`. Usado apenas quando há reação em outro módulo ou efeito assíncrono. |
| `Result` / `Error` | Ver `CLAUDE.md §3`. Métodos de domínio que podem falhar por regra retornam `Result`, não lançam exceção. |

### Value Objects

| Value Object | Estrutura | Invariantes |
|---|---|---|
| `Money` | `decimal Amount`, `CurrencyCode Currency` | Operações só entre mesma moeda; `RoundToCents()` com `AwayFromZero`; fábrica `Money.Brl(x)`. |
| `CurrencyCode` | ISO 4217 (3 letras) | MVP aceita apenas `BRL`. |
| `InterestRate` | `decimal Rate` (fração), `RatePeriod Period` (`Monthly`/`Yearly`) | 0 ≤ Rate ≤ 10 (1000%); `ToMonthly()`/`ToYearly()` por juros compostos (BR-DEBT-003). |
| `Percentage` | `decimal Value` (fração) | Usado em limiares e indicadores; formatação pt-BR na UI. |
| `DateRange` | `DateOnly Start`, `DateOnly End` | Start ≤ End; `Contains`, `Overlaps`. |
| `CompetenceMonth` | `int Year`, `int Month` | Normalizado ao 1º dia no banco; `Next()`, `Previous()`, `FirstDay`, `LastDay`. |
| `DayOfMonth` | `int Value` (1–31) | `ResolveIn(year, month)` aplica BR-GEN-006. |
| `RecurrenceRule` | `Frequency`, `Interval`, `AnchorDay`, `StartDate`, `EndDate?`, `MaxOccurrences?`, `CustomUnit?` | Interval ≥ 1; fim por data **ou** contagem; `Occurrences(DateRange)` determinístico. |
| `CardCycle` | `DayOfMonth ClosingDay`, `DayOfMonth DueDay`, `bool ClosingDayGoesToNext` | `InvoiceFor(DateOnly purchase)` → `(ReferenceMonth, ClosingDate, DueDate)` (BR-BILL-001..005). |
| `Email` | `string Value` (normalizado) | Formato válido, ≤ 254. |
| `Color`, `IconKey` | Strings validadas (paleta e catálogo do design system) | — |
| `TransactionDescription` | `string` 1–200, trim | `Normalized` (maiúsculas, sem acento, sem dígitos de documento) para categorização e deduplicação. |
| `Last4` | 4 dígitos | Somente para exibição. |

## 3. Identity & Access

| Elemento | Tipo | Notas |
|---|---|---|
| `ApplicationUser` | Aggregate root (estende `IdentityUser<Guid>`) | `DisplayName`, `PreferredLocale`, `LastWorkspaceId`, `CreatedAt`, `DeletionRequestedAt`. **Sem dados financeiros.** |
| `UserConsent` | Entidade | Tipo, versão do documento, `GrantedAt`, `RevokedAt`, origem (IP/UA). |
| `DataSubjectRequest` | Aggregate root | `Export`/`Delete`, status, prazos (LGPD). |
| `PlatformRole` | Papel Identity | `PlatformSupport`, `PlatformBilling`, `PlatformAdmin` — separados dos papéis de workspace. |

Invariantes: e-mail confirmado para criar workspace e aceitar convites; 2FA obrigatório para papéis de plataforma.

```mermaid
classDiagram
    class ApplicationUser {
        +Guid Id
        +string Email
        +string DisplayName
        +string PreferredLocale
        +Guid? LastWorkspaceId
        +DateTimeOffset? DeletionRequestedAt
    }
    class UserConsent {
        +ConsentType Type
        +string DocumentVersion
        +DateTimeOffset GrantedAt
        +DateTimeOffset? RevokedAt
    }
    class DataSubjectRequest {
        +RequestType Type
        +RequestStatus Status
        +DateTimeOffset RequestedAt
        +DateTimeOffset? CompletedAt
    }
    ApplicationUser "1" --> "*" UserConsent
    ApplicationUser "1" --> "*" DataSubjectRequest
```

## 4. Workspaces

| Aggregate | Root | Entidades internas | Invariantes principais |
|---|---|---|---|
| Workspace | `Workspace` | `WorkspaceMember` | Exatamente 1 Owner ativo (BR-WS-003); limite de membros (BR-MEM-002); Individual só com Owner (BR-WS-005); papel não auto-alterável (BR-MEM-006). |
| Invitation | `Invitation` | — | Token hash único, uso único, expiração 7 dias, e-mail não pode ser membro ativo (BR-INV-*). |

Membros ficam **dentro** do aggregate `Workspace` porque o limite e a unicidade do Owner são invariantes do conjunto (cardinalidade pequena, ≤ 6). `Invitation` é aggregate separado (ciclo de vida próprio, acesso pelo token).

Eventos: `WorkspaceCreated` (seed de categorias, início do onboarding), `MemberJoined`, `MemberRemoved` (invalida sessões), `OwnershipTransferred`, `WorkspaceDeletionRequested`.

```mermaid
classDiagram
    class Workspace {
        +Guid Id
        +string Name
        +WorkspaceType Type
        +string TimeZoneId
        +CurrencyCode Currency
        +WorkspaceStatus Status
        +DateTimeOffset? OnboardingCompletedAt
        +AddMember()
        +ChangeRole()
        +RemoveMember()
        +TransferOwnership()
        +ConvertToFamily()
    }
    class WorkspaceMember {
        +Guid Id
        +Guid? UserId
        +string DisplayName
        +WorkspaceRole Role
        +Relationship Relationship
        +MemberStatus Status
    }
    class Invitation {
        +Guid Id
        +Guid WorkspaceId
        +Email Email
        +WorkspaceRole Role
        +byte[] TokenHash
        +DateTimeOffset ExpiresAt
        +InvitationStatus Status
        +Accept()
        +Revoke()
    }
    Workspace "1" *-- "1..6" WorkspaceMember
    Workspace "1" --> "*" Invitation
```

## 5. Billing

| Aggregate | Root | Entidades internas | Invariantes |
|---|---|---|---|
| Subscription | `Subscription` | `PaymentMethod` (referência tokenizada), `SubscriptionStatusHistory` | Máquina de estados válida (ver `13-subscription-billing.md`); um trial por usuário (BR-SUB-005); datas coerentes (`TrialEndsAt > TrialStartedAt`). |
| Payment | `Payment` | `PaymentEvent` (imutável) | Unicidade (`Provider`, `ProviderPaymentId`). |
| Plan | `Plan` | — | Catálogo; preço em `Money`. |

`Payment`/`Subscription` têm `WorkspaceId`, mas são acessados por serviços de billing e webhooks fora do contexto de tenant da UI (uso de filtro allowlisted e documentado).

Transições (resumo): `Trialing → Active | PastDue | Canceled`; `Active → PastDue | Canceled`; `PastDue → Active | Suspended | Canceled`; `Suspended → Active | Canceled | Expired`; `Canceled → Expired`. Métodos: `StartTrial`, `Activate`, `MarkPastDue`, `Suspend`, `Cancel`, `Expire`, `Reactivate`, `UpdatePaymentMethod` — cada um retorna `Result` e rejeita transições inválidas.

Eventos: `TrialStarted`, `SubscriptionActivated`, `PaymentApproved`, `PaymentFailed`, `SubscriptionSuspended`, `SubscriptionCanceled`, `SubscriptionExpired` → e-mails, notificações, métricas de produto.

```mermaid
classDiagram
    class Plan {
        +Guid Id
        +string Code
        +Money Price
        +int TrialDays
        +int MaxMembers
    }
    class Subscription {
        +Guid Id
        +Guid WorkspaceId
        +SubscriptionStatus Status
        +string Provider
        +string ProviderCustomerId
        +string ProviderSubscriptionId
        +DateTimeOffset TrialStartedAt
        +DateTimeOffset TrialEndsAt
        +DateTimeOffset? SubscriptionStartedAt
        +DateTimeOffset? NextBillingAt
        +DateTimeOffset? CanceledAt
        +StartTrial()
        +Activate()
        +MarkPastDue()
        +Suspend()
        +Cancel()
    }
    class PaymentMethod {
        +string ProviderPaymentMethodId
        +string Brand
        +Last4 Last4
        +int ExpMonth
        +int ExpYear
    }
    class Payment {
        +Guid Id
        +Money Amount
        +PaymentStatus Status
        +string ProviderPaymentId
    }
    class PaymentEvent {
        +string Type
        +DateTimeOffset OccurredAt
    }
    Plan "1" --> "*" Subscription
    Subscription "1" *-- "0..1" PaymentMethod
    Subscription "1" --> "*" Payment
    Payment "1" *-- "*" PaymentEvent
```

## 6. Ledger

| Aggregate | Root | Internas | Invariantes |
|---|---|---|---|
| Account | `Account` | — | Nome único (verificado no handler + índice), tipo válido, arquivada não recebe lançamentos (BR-ACC-009). **Saldo não é estado do aggregate**: é calculado (BR-ACC-004) por consulta/`BalanceCalculator`. |
| Transaction | `Transaction` | `TransactionSplit`, `TransactionTag` (ligação), `Attachment` | Valor > 0; origem conforme tipo (BR-TXN-003); Σ splits = valor (BR-TXN-011); ≤ 10 tags; ≤ 5 anexos; transição de status válida (`Pending ↔ Paid`, `→ Canceled`). |
| TransferGroup | (sem root persistida) | — | As duas pernas são criadas/alteradas/excluídas juntas pelo serviço `TransferService` na mesma transação de banco (BR-TXN-009). |
| Category | `Category` | — | Máx. 2 níveis; kind imutável se em uso; sistema não editável. |
| Tag | `Tag` | — | Nome único. |

Serviços de domínio: `TransferService` (cria pares coerentes), `BalanceCalculator` (função pura sobre lista de efeitos), `CategoryMergeService`.

Eventos (só os úteis): `TransactionPaid` (orçamento/alertas, metas vinculadas), `TransactionCategorized` (aprendizado de regras, quando originado de correção do usuário), `BudgetRelevantTransactionChanged` agregado internamente → recalcular alertas de orçamento.

```mermaid
classDiagram
    class Account {
        +Guid Id
        +Guid WorkspaceId
        +string Name
        +AccountType Type
        +Money InitialBalance
        +DateOnly InitialBalanceDate
        +bool IncludeInTotal
        +AccountStatus Status
        +Archive()
    }
    class Transaction {
        +Guid Id
        +Guid WorkspaceId
        +TransactionType Type
        +TransactionStatus Status
        +TransactionDescription Description
        +Money Amount
        +DateOnly Date
        +DateOnly? DueDate
        +DateOnly CompetenceDate
        +Guid? AccountId
        +Guid? CreditCardId
        +Guid? CreditCardInvoiceId
        +Guid? CategoryId
        +Guid? TransferGroupId
        +Guid? InstallmentPlanId
        +int? InstallmentNumber
        +Guid? RecurringTransactionId
        +DateOnly? OccurrenceDate
        +Guid? ResponsibleMemberId
        +TransactionSource Source
        +MarkAsPaid()
        +Cancel()
        +Split()
        +IsOverdue(today) bool
    }
    class TransactionSplit {
        +Guid CategoryId
        +Money Amount
    }
    class Attachment {
        +string FileName
        +string ContentType
        +long SizeBytes
        +string StorageKey
    }
    class Category {
        +Guid Id
        +Guid? ParentId
        +string Name
        +CategoryKind Kind
        +ExpenseClass? ExpenseClass
        +bool IsSystem
        +bool Archived
    }
    class Tag {
        +Guid Id
        +string Name
    }
    Transaction "1" *-- "0..20" TransactionSplit
    Transaction "1" *-- "0..5" Attachment
    Transaction "*" --> "0..10" Tag
    Transaction "*" --> "0..1" Account
    Transaction "*" --> "0..1" Category
    Category "1" --> "*" Category : subcategorias
```

## 7. Cards

| Aggregate | Root | Internas | Invariantes |
|---|---|---|---|
| CreditCard | `CreditCard` | — (`CardCycle` VO) | Dias 1–31, limite ≥ 0; mudança de ciclo afeta só faturas não fechadas (BR-CARD-005). |
| CreditCardInvoice | `CreditCardInvoice` | — | Unicidade (cartão, mês de referência); status coerente com pagamentos; período e vencimento imutáveis após fechamento. Totais calculados a partir das transações (cache opcional `TotalAmountCached` recalculado). |
| InstallmentPlan | `InstallmentPlan` | — (as parcelas são `Transaction`s no aggregate Transaction) | 2 ≤ N ≤ 72; Σ parcelas = total (BR-INST-002). |

A entidade "Installment" do prompt é representada pela **`Transaction` com `InstallmentPlanId` + `InstallmentNumber`**, evitando duas fontes de verdade para o mesmo lançamento.

Engines/serviços: `InstallmentEngine` (puro: divide valor, calcula faturas/datas), `InvoiceAssignmentService` (usa `CardCycle`), `CardLimitCalculator` (BR-CARD-003/004).

Eventos: `InvoiceClosed` (notificação "fatura fechou", transporte de saldo), `InvoicePaid`.

```mermaid
classDiagram
    class CreditCard {
        +Guid Id
        +string Name
        +CardBrand Brand
        +Money Limit
        +CardCycle Cycle
        +Guid? PaymentAccountId
        +CardStatus Status
    }
    class CardCycle {
        +DayOfMonth ClosingDay
        +DayOfMonth DueDay
        +bool ClosingDayGoesToNext
        +InvoiceFor(DateOnly) InvoicePeriod
    }
    class CreditCardInvoice {
        +Guid Id
        +Guid CreditCardId
        +CompetenceMonth ReferenceMonth
        +DateOnly PeriodStart
        +DateOnly ClosingDate
        +DateOnly DueDate
        +InvoiceStatus Status
        +Money CarriedOverAmount
        +Close()
        +RegisterPayment()
    }
    class InstallmentPlan {
        +Guid Id
        +string Description
        +Money TotalAmount
        +Money? CashPrice
        +int InstallmentCount
        +DateOnly PurchaseDate
        +Guid? CreditCardId
        +Guid? AccountId
    }
    CreditCard *-- CardCycle
    CreditCard "1" --> "*" CreditCardInvoice
    CreditCard "1" --> "*" InstallmentPlan
```

## 8. Planning

| Aggregate | Root | Internas | Invariantes |
|---|---|---|---|
| Budget | `Budget` | `BudgetItem`, `BudgetAlertRecord` | Um por (workspace, mês); item por categoria único; planejado > 0; cada limiar disparado uma vez (BR-BUD-006). |
| RecurringTransaction | `RecurringTransaction` | — (`RecurrenceRule` VO) | Regra válida; edição em três modos (BR-REC-006..008) orquestrada por `RecurrenceEditService`. `MaterializedUntil` monotônico. |
| Goal | `Goal` | `GoalContribution` | Atual ≥ 0; no máximo uma `EmergencyFund` ativa (verificado no handler + índice parcial). |

Engines: `BudgetEngine` (planejado × realizado, limiares), `RecurrenceEngine` (ocorrências em intervalo), `GoalCalculator` (contribuição necessária, previsão — BR-GOAL-003/004), `EmergencyFundCalculator` (BR-RES-*).

Eventos: `BudgetThresholdReached` (notificação), `GoalCompleted` (gamificação discreta), `RecurringTransactionChanged` (rematerialização).

```mermaid
classDiagram
    class Budget {
        +Guid Id
        +CompetenceMonth Month
        +AddItem()
        +UpdateItem()
        +RecordAlert()
    }
    class BudgetItem {
        +Guid CategoryId
        +Money Planned
    }
    class BudgetAlertRecord {
        +Guid BudgetItemId
        +int ThresholdPercent
        +DateTimeOffset SentAt
    }
    class RecurringTransaction {
        +Guid Id
        +TransactionType Type
        +Money Amount
        +bool IsEstimatedAmount
        +RecurrenceRule Rule
        +DateOnly MaterializedUntil
        +RecurrenceStatus Status
        +Pause()
        +Resume()
        +SplitAt(DateOnly)
    }
    class Goal {
        +Guid Id
        +string Name
        +GoalType Type
        +Money Target
        +DateOnly? TargetDate
        +Money InitialAmount
        +Money? PlannedMonthlyContribution
        +Guid? LinkedAccountId
        +GoalStatus Status
        +Contribute()
        +Withdraw()
    }
    class GoalContribution {
        +Money Amount
        +DateOnly Date
        +ContributionKind Kind
    }
    Budget "1" *-- "*" BudgetItem
    Budget "1" *-- "*" BudgetAlertRecord
    Goal "1" *-- "*" GoalContribution
```

## 9. Debts

| Aggregate | Root | Internas | Invariantes |
|---|---|---|---|
| Debt | `Debt` | `DebtPayment`, `DebtBalanceHistory` | Saldo ≥ 0; taxa com periodicidade; `PaidOff` quando saldo ≤ 0,01 (BR-DEBT-008); atraso derivado (BR-DEBT-005). |
| DebtPlan | `DebtPlan` | `DebtPlanPriority`, `DebtPlanLumpSum` | Um ativo por workspace (BR-DEBT-011); guarda `EngineVersion`, `InputHash` e resumo do resultado. |

`DebtStrategy` é um **enum/VO** (`Avalanche`, `Snowball`, `CashFlowRelease`, `Custom`), não entidade. O cronograma detalhado é recalculável pelo `DebtEngine` e **não** é persistido linha a linha (apenas o resumo e os inputs).

Eventos: `DebtPaidOff` (celebração discreta, recálculo do plano), `DebtBalanceUpdated` (recalcular plano ativo e saúde financeira).

```mermaid
classDiagram
    class Debt {
        +Guid Id
        +string Creditor
        +DebtType Type
        +Money CurrentBalance
        +DateOnly BalanceReferenceDate
        +InterestRate? Rate
        +InterestRate? Cet
        +AmortizationSystem Amortization
        +int? RemainingInstallments
        +Money? InstallmentAmount
        +Money? MinimumPayment
        +DayOfMonth? DueDay
        +bool AllowsPrepayment
        +DebtStatus Status
        +RegisterPayment()
        +UpdateBalance()
        +IsDelinquent(today) bool
    }
    class DebtPayment {
        +DateOnly Date
        +Money Amount
        +Money? Principal
        +Money? Interest
        +Guid? TransactionId
    }
    class DebtPlan {
        +Guid Id
        +DebtStrategy Strategy
        +Money MonthlyBudget
        +Money ExtraMonthly
        +bool IsActive
        +string EngineVersion
        +string InputHash
    }
    class DebtPlanLumpSum {
        +DateOnly Date
        +Money Amount
    }
    class DebtPlanPriority {
        +Guid DebtId
        +int Position
    }
    Debt "1" *-- "*" DebtPayment
    DebtPlan "1" *-- "*" DebtPlanLumpSum
    DebtPlan "1" *-- "*" DebtPlanPriority
```

## 10. Wealth

| Aggregate | Root | Internas | Invariantes |
|---|---|---|---|
| Asset | `Asset` | `AssetValuation` | Não vinculado a conta (BR-NW-004); valor ≥ 0. |
| Liability | `Liability` | — | Apenas passivos **manuais** não modelados como dívida/cartão (ex.: valor a devolver sem cronograma). A visão "Passivos" completa é um read model (dívidas + cartões + contas negativas + manuais). |
| FinancialSnapshot | `FinancialSnapshot` | — | Imutável; único por (workspace, data, tipo). |

Serviço: `NetWorthCalculator` (BR-NW-001..003).

## 11. Intelligence

Majoritariamente **engines puros** + read models persistidos para histórico.

| Elemento | Tipo | Descrição |
|---|---|---|
| `CashFlowEngine` | Engine | Projeção diária/mensal, `FutureCashDeficit`, explicação (BR-CF-*). Inputs montados por `CashFlowInputBuilder` (Application). |
| `PurchaseSimulator` ("Posso comprar?") | Engine | Compara projeção base × projeção com a compra; impacto em orçamento, metas, plano de dívidas e comprometimento de renda. |
| `FinancialHealthEngine` | Engine | Indicadores (SavingsRate, DebtToIncome, EssentialExpenseRatio, EmergencyFundCoverage, CreditCardUtilization, CashFlowMargin, DebtServiceRatio, BudgetAdherence) versionados. |
| `FinancialInsightEngine` | Engine | Regras de insight sobre agregados; cada insight carrega os números de origem. |
| `RecoveryPlanEngine` | Engine | Determina a etapa atual (1–7) e ações a partir de indicadores, dívidas e reserva. |
| `HealthAssessment` | Aggregate (read model) | Resultado mensal dos indicadores + `MethodologyVersion`. |
| `FinancialInsight` | Aggregate | Status (`New`, `Seen`, `Dismissed`, `ActedOn`), `DedupKey`, dados de origem. |
| `FinancialDiagnosis` | Aggregate | Diagnóstico inicial/periódico gerado a partir do onboarding + dados. |
| `OnboardingProfile` | Aggregate | Respostas do onboarding (renda declarada, tipo de renda, dependentes, objetivos). Usado como fallback declarado (BR-RES-002). |

Eventos: `FutureCashDeficitDetected` (notificação), `InsightGenerated`.

```mermaid
classDiagram
    class CashFlowEngine {
        +Project(CashFlowInput) CashFlowProjection
    }
    class CashFlowProjection {
        +List~ProjectedDay~ Days
        +FutureCashDeficit? Deficit
        +Explanation Explanation
        +string EngineVersion
    }
    class FinancialHealthEngine {
        +Assess(HealthInput) HealthResult
    }
    class HealthAssessment {
        +CompetenceMonth Month
        +string MethodologyVersion
        +decimal? Score
    }
    class IndicatorValue {
        +string Code
        +decimal? Value
        +Classification Classification
    }
    class FinancialInsight {
        +string Type
        +Severity Severity
        +string DedupKey
        +InsightStatus Status
    }
    CashFlowEngine ..> CashFlowProjection
    FinancialHealthEngine ..> HealthAssessment
    HealthAssessment "1" *-- "*" IndicatorValue
```

## 12. Integrations

| Aggregate | Root | Internas | Invariantes |
|---|---|---|---|
| ImportBatch | `ImportBatch` | `ImportRow` | Máquina de estados `Uploaded → Parsed → Mapped → Reviewing → Importing → Completed | Failed | Canceled | Undone`; nada importa sem revisão (BR-IMP-003). |
| CategorizationRule | `CategorizationRule` | — | Tipo de match sem regex (BR-IMP-009); prioridade. |
| BankConnection (V2) | `BankConnection` | `BankConsent`, `BankAccount` (conta externa mapeada) | Consentimento válido para sincronizar; revogação interrompe sincronização; sem credenciais bancárias armazenadas. |
| `MerchantDictionary` | Catálogo global (não tenant) | Normalização de comerciantes do sistema. |

Engine: `TransactionCategorizationEngine` (pipeline BR-IMP-007), `DuplicateDetector` (BR-IMP-004), parsers `OfxParser`, `CsvParser`, `XlsxParser` (Infrastructure).

## 13. Notifications

| Aggregate | Root | Notas |
|---|---|---|
| Notification | `Notification` | Destinatário `UserId` (+ `WorkspaceId` opcional), tipo, canal, `DedupKey`, `ReadAt`. |
| NotificationPreference | `NotificationPreference` | Por usuário × workspace × tipo × canal. |

Notificações são criadas por handlers de eventos de domínio (via outbox); e-mails são enviados por job.

## 14. Audit

`AuditLog` — entidade append-only (sem aggregate behavior): `OccurredAt`, `WorkspaceId?`, `ActorUserId?`, `ActorType`, `Action`, `EntityType`, `EntityId`, `Changes` (JSON sanitizado), `CorrelationId`, `IpAddress`. Escrito por `IAuditWriter` na mesma transação da operação crítica.

## 15. Cobertura das entidades do Prompt Mestre (§36)

| Entidade solicitada | Representação |
|---|---|
| User | `ApplicationUser` |
| Workspace, WorkspaceMember, Invitation | Workspaces |
| Subscription, Payment, PaymentEvent | Billing (+ `Plan`, `PaymentMethod`) |
| Account, Transaction, Category, Tag | Ledger |
| CreditCard, CreditCardInvoice | Cards |
| Installment | `Transaction` com `InstallmentPlanId`/`InstallmentNumber` + `InstallmentPlan` |
| Budget, BudgetItem | Planning |
| RecurringTransaction | Planning |
| Debt, DebtPayment, DebtPlan | Debts |
| DebtStrategy | Enum/VO `DebtStrategy` (não persistido como tabela) |
| Goal, GoalContribution | Planning |
| Asset, Liability | Wealth |
| FinancialSnapshot | Wealth |
| FinancialInsight | Intelligence |
| Notification | Notifications (+ `NotificationPreference`) |
| BankConnection, BankConsent, BankAccount | Integrations (V2) |
| AuditLog | Audit |

## 16. Eventos de domínio — política

- Usar evento apenas quando há **reação em outro módulo** ou **efeito assíncrono** (e-mail, notificação, recálculo, métrica). Chamadas síncronas dentro do mesmo caso de uso são preferidas.
- Eventos são gravados na tabela `outbox_messages` na **mesma transação** do aggregate e despachados por job (at-least-once); handlers devem ser **idempotentes**.
- Catálogo inicial: `WorkspaceCreated`, `MemberJoined`, `MemberRemoved`, `TrialStarted`, `SubscriptionActivated`, `PaymentFailed`, `SubscriptionSuspended`, `SubscriptionCanceled`, `TransactionPaid`, `InvoiceClosed`, `BudgetThresholdReached`, `DebtPaidOff`, `GoalCompleted`, `FutureCashDeficitDetected`, `ImportCompleted`.
- Não criar eventos "CRUD" genéricos (`TransactionCreated`) sem consumidor real; o `AuditLog` cobre rastreabilidade.
