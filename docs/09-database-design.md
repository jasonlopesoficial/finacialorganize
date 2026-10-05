# 09 — Projeto de Banco de Dados (PostgreSQL)

> Banco: PostgreSQL 17 · Acesso: EF Core 10 + Npgsql · Convenção de nomes: `snake_case` (via `EFCore.NamingConventions` — **NEEDS VALIDATION** de versão compatível com EF Core 10; alternativa: configurar nomes manualmente).
> Regras de negócio referenciadas: `06-business-rules.md`. Modelo de domínio: `08-domain-model.md`.

## 1. Princípios

| Tema | Decisão |
|---|---|
| Dinheiro | `numeric(19,4)`. Nunca `real`/`double precision`/`money`. |
| Taxas | `numeric(12,8)` (fração) + coluna de periodicidade. |
| Indicadores/percentuais calculados | `numeric(19,6)`. |
| Moeda | `char(3)` com `CHECK (currency = 'BRL')` no MVP (remover check ao suportar multi-moeda). |
| Datas financeiras | `date`. |
| Instantes | `timestamptz` (sempre UTC na aplicação). |
| Chaves | `uuid` (v7 gerado na aplicação). Sem `serial` em tabelas de negócio. |
| Enums | `text` + `CHECK (col IN (...))` em vez de tipos `enum` do PostgreSQL (migrations mais simples para adicionar valores). Valores em `snake_case`. |
| Texto | `varchar(n)` com limite de negócio; `text` para notas/JSON bruto. |
| E-mail | `citext` (extensão) para comparação case-insensitive. |
| Busca de descrição | `pg_trgm` + índice GIN em `transactions.description` (V1, quando houver busca textual). |
| Concorrência | Coluna de sistema `xmin` mapeada como token de concorrência (Npgsql) nas tabelas editáveis. |
| Multitenancy | `workspace_id uuid NOT NULL` em toda tabela financeira; `UNIQUE (workspace_id, id)` nas tabelas referenciadas; **FKs compostas** `(workspace_id, x_id) → parent(workspace_id, id)`. |
| Auditoria de linha | `created_at`, `created_by_user_id`, `updated_at`, `updated_by_user_id` nas tabelas editáveis. |
| Soft delete | `is_deleted boolean NOT NULL DEFAULT false`, `deleted_at timestamptz`, `deleted_by_user_id uuid` (ver §8). |

### Por que FKs compostas
Uma FK simples `transactions.account_id → accounts.id` permitiria, por bug, uma transação do workspace A apontar para conta do workspace B. Com `FOREIGN KEY (workspace_id, account_id) REFERENCES ledger.accounts (workspace_id, id)`, o próprio banco impede referência cruzada. No EF Core: `HasAlternateKey(a => new { a.WorkspaceId, a.Id })` no principal e `HasForeignKey(t => new { t.WorkspaceId, t.AccountId }).HasPrincipalKey(a => new { a.WorkspaceId, a.Id })` no dependente. FKs compostas com coluna anulável seguem `MATCH SIMPLE` (não verificadas quando `account_id` é nulo), o que é o comportamento desejado.

## 2. Schemas

| Schema | Conteúdo |
|---|---|
| `identity` | Tabelas do ASP.NET Core Identity, consentimentos, solicitações LGPD |
| `tenancy` | workspaces, membros, convites, onboarding |
| `billing` | planos, assinaturas, meios de pagamento, pagamentos, eventos |
| `ledger` | instituições, contas, categorias, tags, transações, splits, anexos |
| `cards` | cartões, faturas, planos de parcelamento |
| `planning` | orçamentos, recorrências, metas, reserva |
| `debts` | dívidas, pagamentos, histórico de saldo, planos de quitação |
| `wealth` | ativos, avaliações, passivos manuais, snapshots |
| `intelligence` | avaliações de saúde, indicadores, insights, diagnósticos |
| `integrations` | importações, regras de categorização, comerciantes, open finance |
| `notifications` | notificações e preferências |
| `audit` | audit_logs |
| `infra` | outbox, inbox de webhooks, idempotência, feature flags, data protection keys |
| `hangfire` | Gerenciado pelo Hangfire.PostgreSql (fora das migrations do EF) |

Um único `DbContext` (`AppDbContext`) mapeia todos os schemas da aplicação no MVP; o Identity usa o mesmo contexto (herdando `IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>`) com `HasDefaultSchema` por configuração de entidade.

## 3. Modelo conceitual

```mermaid
flowchart TB
    U["Usuário"] -- "participa de" --> M["Membro"]
    M -- "pertence a" --> W["Workspace"]
    W -- "possui" --> S["Assinatura"]
    W -- "possui" --> A["Contas"]
    W -- "possui" --> C["Cartões"]
    W -- "possui" --> CAT["Categorias"]
    A -- "movimentadas por" --> T["Transações"]
    C -- "recebem" --> T
    C -- "agrupam em" --> F["Faturas"]
    T -- "classificadas em" --> CAT
    W -- "possui" --> O["Orçamentos"]
    W -- "possui" --> R["Recorrências"]
    R -- "geram" --> T
    W -- "possui" --> D["Dívidas"]
    D -- "quitadas por" --> P["Planos de quitação"]
    W -- "possui" --> G["Metas"]
    W -- "possui" --> PAT["Ativos e passivos"]
    W -- "acumula" --> SNAP["Snapshots, indicadores, insights"]
```

## 4. Modelo lógico — ERDs por contexto

> Tipos no ERD são simplificados (o Mermaid não aceita parênteses em tipos). Os tipos exatos estão no dicionário físico (§5).

### 4.1 Identidade, tenancy e billing

```mermaid
erDiagram
    asp_net_users ||--o{ workspace_members : "participa"
    asp_net_users ||--o{ user_consents : "concede"
    asp_net_users ||--o{ data_subject_requests : "solicita"
    workspaces ||--|{ workspace_members : "tem"
    workspaces ||--o{ invitations : "emite"
    workspaces ||--o| onboarding_profiles : "tem"
    workspaces ||--o| subscriptions : "assina"
    plans ||--o{ subscriptions : "define"
    subscriptions ||--o{ payment_methods : "usa"
    subscriptions ||--o{ payments : "gera"
    subscriptions ||--o{ subscription_status_history : "registra"
    payments ||--o{ payment_events : "registra"

    asp_net_users {
        uuid id PK
        citext email
        text display_name
        timestamptz deletion_requested_at
    }
    workspaces {
        uuid id PK
        text name
        text type
        text time_zone_id
        char currency
        text status
    }
    workspace_members {
        uuid id PK
        uuid workspace_id FK
        uuid user_id FK
        text role
        text relationship
        text status
    }
    invitations {
        uuid id PK
        uuid workspace_id FK
        citext email
        bytea token_hash
        timestamptz expires_at
        text status
    }
    onboarding_profiles {
        uuid workspace_id PK
        numeric declared_monthly_income
        text income_type
        jsonb answers
    }
    plans {
        uuid id PK
        text code
        numeric price
        int trial_days
    }
    subscriptions {
        uuid id PK
        uuid workspace_id FK
        uuid plan_id FK
        text status
        text provider
        text provider_subscription_id
        timestamptz trial_ends_at
        timestamptz next_billing_at
    }
    payment_methods {
        uuid id PK
        uuid subscription_id FK
        text provider_payment_method_id
        text brand
        char last4
    }
    payments {
        uuid id PK
        uuid subscription_id FK
        text provider_payment_id
        numeric amount
        text status
    }
    payment_events {
        uuid id PK
        uuid payment_id FK
        text type
        timestamptz occurred_at
    }
    subscription_status_history {
        uuid id PK
        uuid subscription_id FK
        text from_status
        text to_status
    }
    user_consents {
        uuid id PK
        uuid user_id FK
        text consent_type
        text document_version
    }
    data_subject_requests {
        uuid id PK
        uuid user_id FK
        text type
        text status
    }
```

### 4.2 Ledger e cartões

```mermaid
erDiagram
    workspaces ||--o{ accounts : "tem"
    workspaces ||--o{ categories : "tem"
    workspaces ||--o{ tags : "tem"
    workspaces ||--o{ credit_cards : "tem"
    institutions ||--o{ accounts : "emite"
    institutions ||--o{ credit_cards : "emite"
    categories ||--o{ categories : "subcategoria"
    accounts ||--o{ transactions : "movimenta"
    credit_cards ||--o{ transactions : "recebe"
    credit_cards ||--o{ credit_card_invoices : "fatura"
    credit_card_invoices ||--o{ transactions : "agrupa"
    categories ||--o{ transactions : "classifica"
    transactions ||--o{ transaction_splits : "divide"
    categories ||--o{ transaction_splits : "classifica"
    transactions ||--o{ transaction_tags : "marca"
    tags ||--o{ transaction_tags : "marca"
    transactions ||--o{ attachments : "anexa"
    installment_plans ||--|{ transactions : "parcela"
    recurring_transactions ||--o{ transactions : "materializa"
    workspace_members ||--o{ transactions : "responsavel"

    accounts {
        uuid id PK
        uuid workspace_id FK
        text name
        text type
        numeric initial_balance
        date initial_balance_date
        bool include_in_total
        text status
    }
    categories {
        uuid id PK
        uuid workspace_id FK
        uuid parent_id FK
        text name
        text kind
        text expense_class
        bool is_system
    }
    tags {
        uuid id PK
        uuid workspace_id FK
        text name
    }
    transactions {
        uuid id PK
        uuid workspace_id FK
        text type
        text status
        text description
        numeric amount
        date date
        date due_date
        date competence_date
        uuid account_id FK
        uuid credit_card_id FK
        uuid credit_card_invoice_id FK
        uuid category_id FK
        uuid transfer_group_id
        uuid installment_plan_id FK
        smallint installment_number
        uuid recurring_transaction_id FK
        date occurrence_date
    }
    transaction_splits {
        uuid id PK
        uuid transaction_id FK
        uuid category_id FK
        numeric amount
    }
    transaction_tags {
        uuid transaction_id PK
        uuid tag_id PK
    }
    attachments {
        uuid id PK
        uuid transaction_id FK
        text storage_key
        bigint size_bytes
    }
    credit_cards {
        uuid id PK
        uuid workspace_id FK
        text name
        text brand
        numeric credit_limit
        smallint closing_day
        smallint due_day
    }
    credit_card_invoices {
        uuid id PK
        uuid credit_card_id FK
        date reference_month
        date closing_date
        date due_date
        text status
    }
    installment_plans {
        uuid id PK
        uuid workspace_id FK
        numeric total_amount
        smallint installment_count
        date purchase_date
    }
    institutions {
        uuid id PK
        text name
        text compe_code
    }
    recurring_transactions {
        uuid id PK
        uuid workspace_id FK
    }
    workspace_members {
        uuid id PK
        uuid workspace_id FK
    }
```

### 4.3 Planejamento, dívidas e patrimônio

```mermaid
erDiagram
    workspaces ||--o{ budgets : "tem"
    budgets ||--|{ budget_items : "contém"
    categories ||--o{ budget_items : "orça"
    budget_items ||--o{ budget_alerts : "dispara"
    workspaces ||--o{ recurring_transactions : "tem"
    workspaces ||--o{ goals : "tem"
    goals ||--o{ goal_contributions : "recebe"
    workspaces ||--o| emergency_fund_settings : "configura"
    goals ||--o| emergency_fund_settings : "representa"
    workspaces ||--o{ debts : "tem"
    debts ||--o{ debt_payments : "recebe"
    debts ||--o{ debt_balance_history : "registra"
    workspaces ||--o{ debt_plans : "tem"
    debt_plans ||--o{ debt_plan_priorities : "ordena"
    debts ||--o{ debt_plan_priorities : "priorizada"
    debt_plans ||--o{ debt_plan_lump_sums : "aporta"
    workspaces ||--o{ assets : "tem"
    assets ||--o{ asset_valuations : "avalia"
    workspaces ||--o{ liabilities : "tem"
    workspaces ||--o{ financial_snapshots : "registra"

    budgets {
        uuid id PK
        uuid workspace_id FK
        date month
    }
    budget_items {
        uuid id PK
        uuid budget_id FK
        uuid category_id FK
        numeric planned_amount
    }
    budget_alerts {
        uuid id PK
        uuid budget_item_id FK
        smallint threshold_percent
    }
    recurring_transactions {
        uuid id PK
        uuid workspace_id FK
        text frequency
        smallint interval
        date start_date
        date materialized_until
    }
    goals {
        uuid id PK
        uuid workspace_id FK
        text type
        numeric target_amount
        date target_date
    }
    goal_contributions {
        uuid id PK
        uuid goal_id FK
        numeric amount
        date date
    }
    emergency_fund_settings {
        uuid workspace_id PK
        uuid goal_id FK
        smallint target_months
    }
    debts {
        uuid id PK
        uuid workspace_id FK
        text creditor
        text type
        numeric current_balance
        numeric interest_rate
        text interest_rate_period
    }
    debt_payments {
        uuid id PK
        uuid debt_id FK
        numeric amount
        date date
    }
    debt_balance_history {
        uuid id PK
        uuid debt_id FK
        numeric balance
        date reference_date
    }
    debt_plans {
        uuid id PK
        uuid workspace_id FK
        text strategy
        numeric monthly_budget
        bool is_active
    }
    debt_plan_priorities {
        uuid debt_plan_id PK
        uuid debt_id PK
        smallint position
    }
    debt_plan_lump_sums {
        uuid id PK
        uuid debt_plan_id FK
        date date
        numeric amount
    }
    assets {
        uuid id PK
        uuid workspace_id FK
        text type
        numeric current_value
    }
    asset_valuations {
        uuid id PK
        uuid asset_id FK
        numeric value
        date valuation_date
    }
    liabilities {
        uuid id PK
        uuid workspace_id FK
        numeric current_balance
    }
    financial_snapshots {
        uuid id PK
        uuid workspace_id FK
        date snapshot_date
        numeric net_worth
    }
```

### 4.4 Inteligência, integrações, notificações, auditoria e infraestrutura

```mermaid
erDiagram
    workspaces ||--o{ health_assessments : "avalia"
    health_assessments ||--|{ health_indicator_values : "contém"
    workspaces ||--o{ financial_insights : "recebe"
    workspaces ||--o{ financial_diagnoses : "recebe"
    workspaces ||--o{ import_batches : "importa"
    import_batches ||--|{ import_rows : "contém"
    workspaces ||--o{ categorization_rules : "define"
    workspaces ||--o{ bank_connections : "conecta"
    bank_connections ||--o{ bank_consents : "autoriza"
    bank_connections ||--o{ bank_accounts : "expõe"
    asp_net_users ||--o{ notifications : "recebe"
    asp_net_users ||--o{ notification_preferences : "configura"
    feature_flags ||--o{ feature_flag_overrides : "sobrescreve"

    health_assessments {
        uuid id PK
        uuid workspace_id FK
        date reference_month
        text methodology_version
        numeric score
    }
    health_indicator_values {
        uuid id PK
        uuid assessment_id FK
        text indicator_code
        numeric value
        text classification
    }
    financial_insights {
        uuid id PK
        uuid workspace_id FK
        text type
        text dedup_key
        jsonb data
        text status
    }
    financial_diagnoses {
        uuid id PK
        uuid workspace_id FK
        jsonb result
        text engine_version
    }
    import_batches {
        uuid id PK
        uuid workspace_id FK
        text format
        bytea file_sha256
        text status
    }
    import_rows {
        uuid id PK
        uuid batch_id FK
        int row_number
        jsonb raw
        text decision
    }
    categorization_rules {
        uuid id PK
        uuid workspace_id FK
        text match_type
        text pattern
        uuid category_id FK
    }
    bank_connections {
        uuid id PK
        uuid workspace_id FK
        text provider
        text status
    }
    bank_consents {
        uuid id PK
        uuid connection_id FK
        text provider_consent_id
        timestamptz expires_at
    }
    bank_accounts {
        uuid id PK
        uuid connection_id FK
        text provider_account_id
        uuid mapped_account_id FK
    }
    notifications {
        uuid id PK
        uuid user_id FK
        uuid workspace_id FK
        text type
        timestamptz read_at
    }
    notification_preferences {
        uuid id PK
        uuid user_id FK
        uuid workspace_id FK
        text notification_type
        text channel
    }
    audit_logs {
        uuid id PK
        uuid workspace_id
        uuid actor_user_id
        text action
        timestamptz occurred_at
    }
    outbox_messages {
        uuid id PK
        text type
        jsonb payload
        timestamptz processed_at
    }
    inbox_webhook_events {
        uuid id PK
        text provider
        text event_id
        text status
    }
    idempotency_keys {
        uuid id PK
        text key
        uuid user_id
    }
    feature_flags {
        text key PK
        bool enabled_default
    }
    feature_flag_overrides {
        uuid id PK
        text flag_key FK
        text scope
        uuid scope_id
    }
    data_protection_keys {
        int id PK
        text friendly_name
        text xml
    }
```

## 5. Modelo físico — dicionário de tabelas

Convenções omitidas por brevidade em cada tabela (aplicam-se quando marcadas **[A]** auditável, **[S]** soft delete, **[T]** tenant):
- **[A]**: `created_at timestamptz NOT NULL`, `created_by_user_id uuid NULL`, `updated_at timestamptz NULL`, `updated_by_user_id uuid NULL`, `xmin` como token de concorrência.
- **[S]**: `is_deleted boolean NOT NULL DEFAULT false`, `deleted_at timestamptz NULL`, `deleted_by_user_id uuid NULL`; índices de negócio são **parciais** `WHERE NOT is_deleted`.
- **[T]**: `workspace_id uuid NOT NULL` com FK para `tenancy.workspaces(id)` e `UNIQUE (workspace_id, id)`.

### 5.1 `identity`

Tabelas padrão do ASP.NET Core Identity com chave `uuid`: `asp_net_users`, `asp_net_roles`, `asp_net_user_roles`, `asp_net_user_claims`, `asp_net_user_logins`, `asp_net_user_tokens`, `asp_net_role_claims` (estrutura definida pelo Identity; não alterar manualmente).

Colunas adicionais em `asp_net_users`:

| Coluna | Tipo | Regras |
|---|---|---|
| display_name | varchar(80) NOT NULL | — |
| preferred_locale | varchar(10) NOT NULL DEFAULT 'pt-BR' | — |
| last_workspace_id | uuid NULL | Sem FK (preferência; validada no uso) |
| created_at | timestamptz NOT NULL | — |
| last_login_at | timestamptz NULL | — |
| deletion_requested_at | timestamptz NULL | Carência LGPD |
| anonymized_at | timestamptz NULL | — |

**`identity.user_consents`** — `id uuid PK`, `user_id uuid NOT NULL FK → asp_net_users`, `consent_type varchar(40) NOT NULL CHECK IN ('terms','privacy_policy','marketing_email','open_finance')`, `document_version varchar(20) NOT NULL`, `granted_at timestamptz NOT NULL`, `revoked_at timestamptz NULL`, `ip_address inet NULL`, `user_agent varchar(300) NULL`. Índice `(user_id, consent_type, granted_at DESC)`.

**`identity.data_subject_requests`** — `id`, `user_id FK`, `type CHECK IN ('export','delete')`, `status CHECK IN ('requested','processing','ready','completed','canceled','failed')`, `requested_at`, `scheduled_for timestamptz NULL` (carência da exclusão), `completed_at`, `export_storage_key varchar(300) NULL`, `export_expires_at timestamptz NULL`. Índice parcial `(status, scheduled_for) WHERE status IN ('requested','processing')`.

**`identity.legal_documents`** — `id`, `type`, `version`, `published_at`, `content_hash bytea`. `UNIQUE (type, version)`.

### 5.2 `tenancy`

**`tenancy.workspaces`** [A] [S]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| name | varchar(60) NOT NULL | `CHECK (char_length(name) >= 2)` |
| type | varchar(20) NOT NULL | `CHECK IN ('individual','family')` |
| owner_user_id | uuid NOT NULL | FK → identity.asp_net_users (desnormalização de leitura; fonte de verdade é o membro Owner) |
| time_zone_id | varchar(64) NOT NULL DEFAULT 'America/Sao_Paulo' | IANA |
| currency | char(3) NOT NULL DEFAULT 'BRL' | `CHECK (currency = 'BRL')` |
| locale | varchar(10) NOT NULL DEFAULT 'pt-BR' | — |
| status | varchar(20) NOT NULL | `CHECK IN ('active','read_only','pending_deletion','deleted')` |
| onboarding_completed_at | timestamptz NULL | — |
| deletion_scheduled_for | timestamptz NULL | — |

Índices: `(owner_user_id)`.

**`tenancy.workspace_members`** [A] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| workspace_id | uuid NOT NULL | FK |
| user_id | uuid NULL | FK → asp_net_users; NULL = dependente sem login |
| display_name | varchar(80) NOT NULL | — |
| role | varchar(20) NOT NULL | `CHECK IN ('owner','admin','member','viewer')` |
| relationship | varchar(20) NOT NULL | `CHECK IN ('self','spouse','partner','adult','dependent','other')` |
| status | varchar(20) NOT NULL | `CHECK IN ('active','removed')` |
| joined_at | timestamptz NOT NULL | — |
| removed_at | timestamptz NULL | — |

Constraints: `UNIQUE (workspace_id, user_id) WHERE status = 'active' AND user_id IS NOT NULL`; `UNIQUE (workspace_id) WHERE role = 'owner' AND status = 'active'` (um Owner); `CHECK (user_id IS NOT NULL OR role IN ('member','viewer'))` (Owner/Admin sempre com login; membro sem login não tem acesso efetivo, o papel é apenas nominal). Índice: `(user_id) WHERE status = 'active'` (listar workspaces do usuário).

**`tenancy.invitations`** [A] [T] — `id`, `workspace_id`, `email citext NOT NULL`, `role varchar(20) CHECK IN ('admin','member','viewer')`, `relationship varchar(20)`, `token_hash bytea NOT NULL UNIQUE`, `invited_by_user_id uuid NOT NULL`, `expires_at timestamptz NOT NULL`, `status CHECK IN ('pending','accepted','declined','revoked','expired')`, `accepted_by_user_id uuid NULL`, `responded_at timestamptz NULL`. `UNIQUE (workspace_id, email) WHERE status = 'pending'`. Índice `(status, expires_at) WHERE status = 'pending'` (job de expiração).

**`tenancy.onboarding_profiles`** [A] — `workspace_id uuid PK FK`, `declared_monthly_income numeric(19,4) NULL CHECK (>= 0)`, `income_type varchar(10) CHECK IN ('fixed','variable','mixed')`, `usual_income_day smallint NULL CHECK BETWEEN 1 AND 31`, `dependents_count smallint NULL CHECK (>= 0)`, `declared_essential_expenses numeric(19,4) NULL`, `has_overdraft_usage boolean`, `has_emergency_fund boolean`, `goals text[] NOT NULL DEFAULT '{}'`, `answers jsonb NOT NULL DEFAULT '{}'` (respostas brutas versionadas), `completed_steps text[]`, `version smallint NOT NULL`.

### 5.3 `billing`

**`billing.plans`** — `id`, `code varchar(40) UNIQUE`, `name varchar(80)`, `price numeric(19,4) CHECK (> 0)`, `currency char(3)`, `billing_interval varchar(10) CHECK IN ('month','year')`, `trial_days smallint CHECK (>= 0)`, `max_members smallint CHECK (>= 1)`, `is_active boolean`, `provider_plan_ids jsonb` (ids por provedor). Seed: `standard_monthly`, R$ 19,90, 30 dias, 6 membros.

**`billing.subscriptions`** [A]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| workspace_id | uuid NOT NULL | FK; `UNIQUE (workspace_id) WHERE status NOT IN ('canceled','expired')` (uma vigente) |
| plan_id | uuid NOT NULL | FK |
| payer_user_id | uuid NOT NULL | FK |
| status | varchar(20) NOT NULL | `CHECK IN ('trialing','active','past_due','suspended','canceled','expired')` |
| provider | varchar(30) NOT NULL | `mercado_pago`, `stripe`, `fake` |
| provider_customer_id | varchar(100) NULL | — |
| provider_subscription_id | varchar(100) NULL | `UNIQUE (provider, provider_subscription_id)` |
| trial_started_at / trial_ends_at | timestamptz NULL | `CHECK (trial_ends_at > trial_started_at)` |
| subscription_started_at | timestamptz NULL | — |
| current_period_start / current_period_end | timestamptz NULL | — |
| next_billing_at | timestamptz NULL | — |
| past_due_since / grace_ends_at | timestamptz NULL | Dunning |
| cancel_at_period_end | boolean NOT NULL DEFAULT false | — |
| canceled_at / ended_at | timestamptz NULL | — |
| cancellation_reason | varchar(40) NULL | Lista fechada (pesquisa de churn) |

Índices: `(status, next_billing_at)`, `(status, grace_ends_at) WHERE status = 'past_due'`, `(payer_user_id)`.

**`billing.trial_registry`** — `id`, `user_id uuid UNIQUE`, `payment_fingerprint varchar(128) NULL UNIQUE` (se o gateway fornecer — **NEEDS VALIDATION**), `started_at`. Suporta BR-SUB-005 sobrevivendo à exclusão do workspace.

**`billing.payment_methods`** [A] — `id`, `workspace_id`, `subscription_id FK`, `provider`, `provider_payment_method_id varchar(100) NOT NULL`, `brand varchar(20)`, `last4 char(4) CHECK (last4 ~ '^[0-9]{4}$')`, `exp_month smallint CHECK BETWEEN 1 AND 12`, `exp_year smallint CHECK BETWEEN 2000 AND 2100`, `is_default boolean`, `removed_at timestamptz NULL`. `UNIQUE (subscription_id) WHERE is_default AND removed_at IS NULL`. **Proibido** adicionar colunas para PAN, CVV ou nome impresso.

**`billing.payments`** — `id`, `workspace_id`, `subscription_id FK`, `provider`, `provider_payment_id varchar(100) NOT NULL`, `amount numeric(19,4) CHECK (> 0)`, `currency`, `status CHECK IN ('pending','approved','rejected','refunded','charged_back','canceled')`, `failure_code varchar(60) NULL` (código normalizado, sem mensagem bruta do emissor), `attempt_number smallint`, `attempted_at`, `paid_at`, `refunded_at`. `UNIQUE (provider, provider_payment_id)`. Índice `(subscription_id, attempted_at DESC)`.

**`billing.payment_events`** — imutável: `id`, `payment_id FK NULL`, `subscription_id FK`, `type varchar(60)`, `occurred_at`, `source CHECK IN ('webhook','reconciliation','user','system')`, `inbox_event_id uuid NULL`, `data jsonb` (sanitizado).

**`billing.subscription_status_history`** — imutável: `id`, `subscription_id FK`, `from_status`, `to_status`, `reason varchar(60)`, `changed_at`, `source`.

### 5.4 `ledger`

**`ledger.institutions`** (catálogo global, sem tenant) — `id`, `name varchar(120)`, `compe_code char(3) NULL`, `ispb char(8) NULL UNIQUE`, `logo_key varchar(100)`, `is_active`. Fonte da lista: **NEEDS VALIDATION** (lista de participantes do STR/BCB).

**`ledger.accounts`** [A] [S] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| name | varchar(60) NOT NULL | `UNIQUE (workspace_id, lower(name)) WHERE NOT is_deleted` |
| type | varchar(20) NOT NULL | `CHECK IN ('checking','savings','wallet','digital','investment','cash','other')` |
| institution_id | uuid NULL | FK → institutions |
| initial_balance | numeric(19,4) NOT NULL DEFAULT 0 | Pode ser negativo |
| initial_balance_date | date NOT NULL | — |
| include_in_total | boolean NOT NULL | — |
| is_emergency_reserve | boolean NOT NULL DEFAULT false | BR-RES-005 |
| owner_member_id | uuid NULL | FK composta → workspace_members |
| color | varchar(9) NOT NULL | `CHECK (color ~ '^#[0-9A-Fa-f]{6}$')` |
| icon | varchar(40) NOT NULL | — |
| status | varchar(20) NOT NULL | `CHECK IN ('active','archived')` |
| sort_order | smallint NOT NULL DEFAULT 0 | — |

**`ledger.categories`** [A] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| parent_id | uuid NULL | FK composta → categories(workspace_id, id) |
| name | varchar(50) NOT NULL | `UNIQUE (workspace_id, coalesce(parent_id, '00000000-0000-0000-0000-000000000000'), kind, lower(name)) WHERE NOT archived` |
| kind | varchar(10) NOT NULL | `CHECK IN ('income','expense')` |
| expense_class | varchar(20) NULL | `CHECK IN ('essential','discretionary','debt_service','savings_investment','other')`; `CHECK ((kind = 'expense') = (expense_class IS NOT NULL))` |
| system_key | varchar(60) NULL | Chave estável do seed (`expense.housing.rent`); `UNIQUE (workspace_id, system_key)` |
| is_system | boolean NOT NULL | — |
| icon, color | varchar | — |
| archived | boolean NOT NULL DEFAULT false | — |
| sort_order | smallint | — |

Profundidade máxima 2: validada no domínio + trigger opcional `CHECK` via função (`parent.parent_id IS NULL`).

**`ledger.tags`** [A] [T] — `id`, `name varchar(30)`, `color`. `UNIQUE (workspace_id, lower(name))`.

**`ledger.transactions`** [A] [S] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| type | varchar(20) NOT NULL | `CHECK IN ('income','expense','transfer','card_payment','refund')` |
| status | varchar(10) NOT NULL | `CHECK IN ('pending','paid','canceled')` |
| description | varchar(200) NOT NULL | — |
| description_normalized | varchar(200) NOT NULL | Para categorização/deduplicação |
| amount | numeric(19,4) NOT NULL | `CHECK (amount > 0)` |
| currency | char(3) NOT NULL | — |
| date | date NOT NULL | Vencimento/ocorrência/pagamento (BR-TXN-006) |
| due_date | date NULL | Vencimento original |
| competence_date | date NOT NULL | — |
| account_id | uuid NULL | FK composta → accounts |
| credit_card_id | uuid NULL | FK composta → credit_cards |
| credit_card_invoice_id | uuid NULL | FK composta → credit_card_invoices |
| category_id | uuid NULL | FK composta → categories |
| transfer_group_id | uuid NULL | — |
| transfer_direction | varchar(3) NULL | `CHECK IN ('out','in')` |
| refund_of_transaction_id | uuid NULL | FK composta → transactions |
| installment_plan_id | uuid NULL | FK composta → installment_plans |
| installment_number | smallint NULL | `CHECK (installment_number >= 1)` |
| recurring_transaction_id | uuid NULL | FK composta → recurring_transactions |
| occurrence_date | date NULL | — |
| is_recurrence_exception | boolean NOT NULL DEFAULT false | — |
| responsible_member_id | uuid NULL | FK composta → workspace_members |
| notes | varchar(2000) NULL | — |
| source | varchar(20) NOT NULL | `CHECK IN ('manual','recurring','installment','import','open_finance','system')` |
| external_id | varchar(120) NULL | FITID/ID do provedor |
| import_batch_id | uuid NULL | FK composta → import_batches |

Check constraints de coerência (BR-TXN-003):
```sql
CHECK (
  (type = 'income'       AND account_id IS NOT NULL AND credit_card_id IS NULL) OR
  (type = 'expense'      AND ((account_id IS NOT NULL) <> (credit_card_id IS NOT NULL))) OR
  (type = 'refund'       AND ((account_id IS NOT NULL) <> (credit_card_id IS NOT NULL))) OR
  (type = 'transfer'     AND account_id IS NOT NULL AND credit_card_id IS NULL
                         AND transfer_group_id IS NOT NULL AND transfer_direction IS NOT NULL) OR
  (type = 'card_payment' AND account_id IS NOT NULL AND credit_card_id IS NOT NULL
                         AND credit_card_invoice_id IS NOT NULL)
)
CHECK ((credit_card_id IS NULL) OR (credit_card_invoice_id IS NOT NULL))
CHECK ((installment_plan_id IS NULL) = (installment_number IS NULL))
CHECK ((recurring_transaction_id IS NULL) = (occurrence_date IS NULL))
```

Índices:
- `(workspace_id, date DESC) WHERE NOT is_deleted` — listagem padrão.
- `(workspace_id, account_id, date) WHERE NOT is_deleted AND status <> 'canceled'` — saldo/extrato.
- `(workspace_id, competence_date, category_id) WHERE NOT is_deleted AND status <> 'canceled'` — orçamento/relatórios.
- `(workspace_id, credit_card_invoice_id) WHERE NOT is_deleted` — fatura.
- `(workspace_id, credit_card_id) WHERE NOT is_deleted AND status <> 'canceled'` — limite.
- `(workspace_id, date) WHERE status = 'pending' AND NOT is_deleted` — contas a pagar/receber, projeção.
- `UNIQUE (recurring_transaction_id, occurrence_date) WHERE recurring_transaction_id IS NOT NULL AND NOT is_deleted` — idempotência (BR-REC-004).
- `UNIQUE (installment_plan_id, installment_number) WHERE installment_plan_id IS NOT NULL AND NOT is_deleted`.
- `(workspace_id, transfer_group_id) WHERE transfer_group_id IS NOT NULL`.
- `(workspace_id, account_id, external_id) WHERE external_id IS NOT NULL` — deduplicação de importação.
- V1: `GIN (description gin_trgm_ops)`.

**`ledger.transaction_splits`** [T] — `id`, `transaction_id` (FK composta, `ON DELETE CASCADE`), `category_id` (FK composta), `amount numeric(19,4) CHECK (> 0)`, `notes varchar(200)`. Σ = valor da transação: validado no domínio (não há check entre linhas; opcional trigger deferrable em V1).

**`ledger.transaction_tags`** [T] — PK `(transaction_id, tag_id)`; FKs compostas; índice `(workspace_id, tag_id)`.

**`ledger.attachments`** [A] [T] — `id`, `workspace_id`, `transaction_id` (FK composta `(workspace_id, transaction_id)`), `file_name varchar(200)`, `content_type varchar(100)`, `size_bytes bigint CHECK (size_bytes BETWEEN 1 AND 10485760)`, `storage_key varchar(300) UNIQUE`, `sha256 bytea`. Sem exclusão lógica: excluir remove registro e arquivo (ADR-017). `scan_status` (antivírus) fica para quando houver o scanner.

### 5.5 `cards`

**`cards.credit_cards`** [A] [S] [T] — `id`, `name varchar(60)` (`UNIQUE (workspace_id, lower(name)) WHERE NOT is_deleted`), `brand CHECK IN ('visa','mastercard','elo','amex','hipercard','other')`, `institution_id NULL`, `credit_limit numeric(19,4) NOT NULL CHECK (>= 0)`, `closing_day smallint NOT NULL CHECK (closing_day BETWEEN 1 AND 31)`, `due_day smallint NOT NULL CHECK (due_day BETWEEN 1 AND 31)`, `closing_day_goes_to_next boolean NOT NULL DEFAULT true`, `payment_account_id uuid NULL` (FK composta → accounts), `last4 char(4) NULL CHECK (last4 ~ '^[0-9]{4}$')`, `owner_member_id NULL`, `color`, `icon`, `status CHECK IN ('active','archived')`.

**`cards.credit_card_invoices`** [A] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| credit_card_id | uuid NOT NULL | FK composta |
| reference_month | date NOT NULL | 1º dia do mês; `CHECK (extract(day from reference_month) = 1)` |
| period_start | date NOT NULL | — |
| closing_date | date NOT NULL | `CHECK (closing_date > period_start)` |
| due_date | date NOT NULL | `CHECK (due_date > closing_date)` |
| status | varchar(20) NOT NULL | `CHECK IN ('open','closed','partially_paid','paid')` |
| carried_over_amount | numeric(19,4) NOT NULL DEFAULT 0 | Pode ser negativo (crédito) |
| total_amount_cached | numeric(19,4) NULL | Cache recalculável |
| paid_amount_cached | numeric(19,4) NULL | Cache recalculável |
| closed_at | timestamptz NULL | — |

`UNIQUE (workspace_id, credit_card_id, reference_month)`. Índices: `(workspace_id, due_date) WHERE status <> 'paid'`; `(credit_card_id, closing_date)`.

**`cards.installment_plans`** [A] [S] [T] — `id`, `description varchar(200)`, `total_amount numeric(19,4) CHECK (> 0)`, `cash_price numeric(19,4) NULL CHECK (> 0)`, `installment_count smallint CHECK BETWEEN 2 AND 72`, `first_installment_amount numeric(19,4)`, `installment_amount numeric(19,4)`, `purchase_date date`, `first_due_date date NULL` (conta), `credit_card_id NULL`, `account_id NULL`, `category_id`, `status CHECK IN ('active','completed','canceled')`. `CHECK ((credit_card_id IS NULL) <> (account_id IS NULL))`; `CHECK (first_installment_amount + installment_amount * (installment_count - 1) = total_amount)`.

### 5.6 `planning`

**`planning.budgets`** [A] [S] [T] — `id`, `month date NOT NULL CHECK (extract(day from month) = 1)`, `notes`. `UNIQUE (workspace_id, month) WHERE NOT is_deleted`.

**`planning.budget_items`** [A] [T] — `id`, `budget_id` (FK composta, cascade), `category_id` (FK composta), `planned_amount numeric(19,4) CHECK (> 0)`. `UNIQUE (budget_id, category_id)`.

**`planning.budget_alerts`** [T] — `id`, `budget_item_id` (FK cascade), `threshold_percent smallint CHECK IN (70,80,90,100)`, `realized_amount numeric(19,4)`, `sent_at`. `UNIQUE (budget_item_id, threshold_percent)`.

**`planning.recurring_transactions`** [A] [S] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| type | varchar(20) | `CHECK IN ('income','expense')` (transferências recorrentes: V1) |
| description | varchar(200) | — |
| amount | numeric(19,4) | `CHECK (amount > 0)` |
| is_estimated_amount | boolean | — |
| category_id, account_id, credit_card_id | uuid | FKs compostas; `CHECK ((account_id IS NULL) <> (credit_card_id IS NULL))` |
| responsible_member_id | uuid NULL | — |
| frequency | varchar(10) | `CHECK IN ('weekly','monthly','quarterly','yearly','custom')` |
| interval | smallint | `CHECK (interval BETWEEN 1 AND 365)` |
| custom_unit | varchar(10) NULL | `CHECK IN ('day','week','month')`; obrigatório se `custom` |
| anchor_day | smallint NULL | `CHECK BETWEEN 1 AND 31` |
| start_date | date | — |
| end_date | date NULL | `CHECK (end_date IS NULL OR end_date >= start_date)` |
| max_occurrences | smallint NULL | `CHECK (max_occurrences > 0)`; `CHECK (end_date IS NULL OR max_occurrences IS NULL)` |
| materialized_until | date NULL | — |
| status | varchar(10) | `CHECK IN ('active','paused','ended')` |
| linked_debt_id | uuid NULL | FK composta → debts (BR-DEBT-009) |

Índice: `(status, materialized_until) WHERE status = 'active' AND NOT is_deleted` (job de materialização).

**`planning.goals`** [A] [S] [T] — `id`, `name varchar(80)`, `type CHECK IN ('emergency_fund','travel','vehicle','home','education','wedding','retirement','other')`, `target_amount numeric(19,4) CHECK (> 0)`, `target_date date NULL`, `initial_amount numeric(19,4) DEFAULT 0 CHECK (>= 0)`, `planned_monthly_contribution numeric(19,4) NULL CHECK (> 0)`, `linked_account_id NULL`, `priority smallint`, `status CHECK IN ('active','paused','achieved','canceled')`, `achieved_at`. `UNIQUE (workspace_id) WHERE type = 'emergency_fund' AND status = 'active' AND NOT is_deleted`.

**`planning.goal_contributions`** [A] [S] [T] — `id`, `goal_id` (FK composta), `amount numeric(19,4) CHECK (> 0)`, `kind CHECK IN ('deposit','withdrawal')`, `date`, `transaction_id NULL`, `notes`.

**`planning.emergency_fund_settings`** [A] — `workspace_id PK`, `goal_id` (FK composta), `target_months smallint CHECK IN (3,6,9,12)`, `manual_essential_monthly numeric(19,4) NULL`, `window_months smallint DEFAULT 6`, `last_calculated_essential numeric(19,4)`, `last_calculated_at`.

### 5.7 `debts`

**`debts.debts`** [A] [S] [T]

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | — |
| creditor | varchar(100) NOT NULL | — |
| type | varchar(30) NOT NULL | `CHECK IN ('credit_card','personal_loan','payroll_loan','vehicle_financing','real_estate_financing','overdraft','personal','tax','other')` |
| original_amount | numeric(19,4) NULL | `CHECK (> 0)` |
| current_balance | numeric(19,4) NOT NULL | `CHECK (current_balance >= 0)` |
| balance_reference_date | date NOT NULL | — |
| balance_is_estimated | boolean NOT NULL DEFAULT false | BR-DEBT-006 |
| interest_rate | numeric(12,8) NULL | `CHECK (interest_rate >= 0 AND interest_rate <= 10)` |
| interest_rate_period | varchar(10) NULL | `CHECK IN ('monthly','yearly')`; `CHECK ((interest_rate IS NULL) = (interest_rate_period IS NULL))` |
| cet_rate / cet_period | numeric(12,8) / varchar(10) NULL | Mesma regra |
| amortization_system | varchar(10) NOT NULL DEFAULT 'unknown' | `CHECK IN ('price','sac','none','unknown')` |
| total_installments / remaining_installments | smallint NULL | `CHECK (remaining_installments <= total_installments)` |
| installment_amount | numeric(19,4) NULL | `CHECK (> 0)` |
| minimum_payment | numeric(19,4) NULL | `CHECK (>= 0)` |
| due_day | smallint NULL | `CHECK BETWEEN 1 AND 31` |
| next_due_date | date NULL | — |
| allows_prepayment | boolean NULL | NULL = não sabe |
| delinquency_override | boolean NULL | BR-DEBT-005 |
| linked_credit_card_id / linked_account_id | uuid NULL | FKs compostas |
| status | varchar(20) | `CHECK IN ('active','renegotiating','paid_off','canceled')` |
| paid_off_at | timestamptz NULL | — |
| notes | varchar(2000) | — |

Índice: `(workspace_id, status) WHERE NOT is_deleted`.

**`debts.debt_payments`** [A] [S] [T] — `id`, `debt_id`, `date`, `amount CHECK (> 0)`, `principal_amount NULL CHECK (>= 0)`, `interest_amount NULL CHECK (>= 0)`, `fees_amount NULL CHECK (>= 0)`, `kind CHECK IN ('regular','extra','settlement')`, `transaction_id NULL` (FK composta). `CHECK (principal_amount IS NULL OR principal_amount + coalesce(interest_amount,0) + coalesce(fees_amount,0) = amount)`.

**`debts.debt_balance_history`** [T] imutável — `id`, `debt_id`, `reference_date`, `balance`, `source CHECK IN ('creation','manual_update','payment','import','open_finance')`, `recorded_at`, `recorded_by_user_id`.

**`debts.debt_plans`** [A] [S] [T] — `id`, `name varchar(80)`, `strategy CHECK IN ('avalanche','snowball','cash_flow_release','custom')`, `monthly_budget numeric(19,4) CHECK (> 0)`, `extra_monthly_amount numeric(19,4) DEFAULT 0 CHECK (>= 0)`, `start_month date`, `is_active boolean`, `engine_version varchar(20)`, `input_hash bytea`, `result_summary jsonb` (meses, data estimada, total pago, juros, economia vs. mínimo), `calculated_at`. `UNIQUE (workspace_id) WHERE is_active AND NOT is_deleted`.

**`debts.debt_plan_priorities`** [T] — PK `(debt_plan_id, debt_id)`, `position smallint`; `UNIQUE (debt_plan_id, position)`.

**`debts.debt_plan_lump_sums`** [T] — `id`, `debt_plan_id`, `date`, `amount CHECK (> 0)`, `description varchar(100)`.

### 5.8 `wealth`

**`wealth.assets`** [A] [S] [T] — `id`, `name varchar(80)`, `type CHECK IN ('investment','real_estate','vehicle','cash','other')`, `current_value numeric(19,4) CHECK (>= 0)`, `valuation_date date`, `notes`, `status CHECK IN ('active','sold','archived')`.

**`wealth.asset_valuations`** [T] imutável — `id`, `asset_id`, `value`, `valuation_date`, `recorded_at`. `UNIQUE (asset_id, valuation_date)`.

**`wealth.liabilities`** [A] [S] [T] — `id`, `name`, `current_balance numeric(19,4) CHECK (>= 0)`, `reference_date`, `notes`, `status`.

**`wealth.financial_snapshots`** [T] imutável — `id`, `snapshot_date date`, `kind CHECK IN ('month_end','onboarding','manual')`, `cash_balance`, `total_assets`, `total_liabilities`, `net_worth`, `monthly_income`, `monthly_expenses`, `debt_total`, `metrics jsonb`, `engine_version`, `created_at`. `UNIQUE (workspace_id, snapshot_date, kind)`.

### 5.9 `intelligence`

**`intelligence.health_assessments`** [T] — `id`, `reference_month date`, `methodology_version varchar(20)`, `score numeric(19,6) NULL`, `data_sufficiency CHECK IN ('full','partial','insufficient')`, `calculated_at`. `UNIQUE (workspace_id, reference_month, methodology_version)`.

**`intelligence.health_indicator_values`** [T] — `id`, `assessment_id` (cascade), `indicator_code varchar(40)`, `value numeric(19,6) NULL`, `classification CHECK IN ('critical','attention','healthy','excellent','unavailable')`, `inputs jsonb` (números de origem). `UNIQUE (assessment_id, indicator_code)`.

**`intelligence.financial_insights`** [T] — `id`, `type varchar(60)`, `severity CHECK IN ('info','positive','attention','critical')`, `title_key varchar(100)`, `parameters jsonb` (valores usados para renderizar o texto via resources), `data jsonb` (evidências), `dedup_key varchar(200)`, `status CHECK IN ('new','seen','dismissed','acted_on','expired')`, `generated_at`, `valid_until`, `engine_version`. `UNIQUE (workspace_id, dedup_key)`; índice `(workspace_id, status, generated_at DESC)`.

**`intelligence.financial_diagnoses`** [T] — `id`, `kind CHECK IN ('initial','periodic')`, `result jsonb`, `recovery_stage smallint CHECK BETWEEN 1 AND 7`, `engine_version`, `created_at`.

### 5.10 `integrations`

**`integrations.import_batches`** [A] [T] — `id`, `target_account_id NULL`, `target_credit_card_id NULL` (`CHECK` exatamente um), `file_name varchar(200)`, `format CHECK IN ('ofx','csv','xlsx')`, `file_sha256 bytea`, `storage_key`, `status CHECK IN ('uploaded','parsed','mapped','reviewing','importing','completed','failed','canceled','undone')`, `column_mapping jsonb`, `total_rows int`, `imported_rows int`, `duplicate_rows int`, `error_code varchar(60)`, `completed_at`, `undo_until timestamptz`. Índice `(workspace_id, target_account_id, file_sha256)`.

**`integrations.import_rows`** [T] — `id`, `batch_id` (cascade), `row_number int`, `raw jsonb`, `parsed_date date NULL`, `parsed_amount numeric(19,4) NULL`, `parsed_type varchar(20)`, `description varchar(200)`, `external_id varchar(120)`, `suggested_category_id NULL`, `suggestion_source varchar(20)`, `duplicate_of_transaction_id NULL`, `issues text[]`, `decision CHECK IN ('pending','import','skip')`, `created_transaction_id NULL`. `UNIQUE (batch_id, row_number)`. Linhas brutas são eliminadas 30 dias após conclusão (minimização).

**`integrations.categorization_rules`** [A] [T] — `id`, `match_type CHECK IN ('equals','starts_with','contains')`, `pattern varchar(100)` (normalizado), `category_id`, `priority smallint`, `source CHECK IN ('user','learned')`, `is_enabled`, `hit_count int`, `last_hit_at`. `UNIQUE (workspace_id, match_type, pattern)`.

**`integrations.merchants`** (global) — `id`, `normalized_name varchar(100) UNIQUE`, `display_name`, `default_category_system_key varchar(60)`, `patterns text[]`.

**`integrations.bank_connections`** (V2) [A] [T] — `id`, `provider varchar(40)`, `provider_connection_id varchar(120)`, `institution_id`, `status CHECK IN ('pending','active','expired','revoked','error')`, `last_sync_at`, `last_error_code`. `UNIQUE (provider, provider_connection_id)`.

**`integrations.bank_consents`** (V2) [T] — `id`, `connection_id`, `provider_consent_id`, `permissions text[]`, `granted_at`, `expires_at`, `revoked_at`, `status`. Sem armazenamento de credenciais bancárias — apenas identificadores do provedor (tokens de acesso, se existirem, ficam cifrados com Data Protection em `encrypted_token bytea`, **NEEDS VALIDATION** conforme provedor).

**`integrations.bank_accounts`** (V2) [T] — `id`, `connection_id`, `provider_account_id`, `type`, `mapped_account_id NULL`, `mapped_credit_card_id NULL`, `last_sync_cursor varchar(200)`. `UNIQUE (connection_id, provider_account_id)`.

### 5.11 `notifications`

**`notifications.notifications`** — `id`, `user_id FK`, `workspace_id NULL`, `type varchar(60)`, `severity`, `title_key`, `parameters jsonb`, `link varchar(300)`, `dedup_key varchar(200)`, `created_at`, `read_at`, `expires_at`. `UNIQUE (user_id, dedup_key)`; índice `(user_id, read_at NULLS FIRST, created_at DESC)`.

**`notifications.notification_preferences`** — `id`, `user_id`, `workspace_id NULL`, `notification_type`, `channel CHECK IN ('in_app','email','push','whatsapp')`, `enabled`. `UNIQUE (user_id, coalesce(workspace_id, zero_uuid), notification_type, channel)`.

### 5.12 `audit`

**`audit.audit_logs`** — append-only.

| Coluna | Tipo | Regras |
|---|---|---|
| id | uuid PK | v7 (ordenável no tempo) |
| occurred_at | timestamptz NOT NULL | — |
| workspace_id | uuid NULL | Sem FK (sobrevive à exclusão do workspace) |
| actor_user_id | uuid NULL | Sem FK (anonimizável) |
| actor_type | varchar(20) | `CHECK IN ('user','platform_admin','system','webhook')` |
| action | varchar(80) NOT NULL | Ex.: `auth.login_succeeded`, `member.removed`, `debt.updated` |
| entity_type / entity_id | varchar(60) / uuid NULL | — |
| changes | jsonb NULL | Sanitizado (sem segredos; valores financeiros apenas quando a ação é financeira) |
| result | varchar(10) | `CHECK IN ('success','failure')` |
| ip_address | inet NULL | Dado pessoal: retenção limitada |
| user_agent | varchar(300) NULL | — |
| correlation_id | varchar(64) | — |

Índices: `(workspace_id, occurred_at DESC)`, `(actor_user_id, occurred_at DESC)`, `(action, occurred_at DESC)`. Permissões: o papel de banco da aplicação recebe apenas `INSERT, SELECT` nesta tabela (sem `UPDATE/DELETE`); expurgo por papel de manutenção separado.

### 5.13 `infra`

**`infra.outbox_messages`** — `id`, `occurred_at`, `type varchar(200)`, `payload jsonb`, `workspace_id NULL`, `correlation_id`, `processed_at NULL`, `attempts smallint DEFAULT 0`, `next_attempt_at`, `last_error varchar(2000)`. Índice `(next_attempt_at) WHERE processed_at IS NULL`.

**`infra.inbox_webhook_events`** — `id`, `provider varchar(30)`, `event_id varchar(150) NOT NULL`, `event_type varchar(100)`, `resource_id varchar(150)`, `signature_valid boolean`, `payload jsonb` (sanitizado), `received_at`, `status CHECK IN ('received','processing','processed','failed','ignored')`, `attempts smallint`, `processed_at`, `last_error`. **`UNIQUE (provider, event_id)`** (idempotência). Índice `(status, received_at) WHERE status IN ('received','failed')`.

**`infra.idempotency_keys`** — `id`, `key varchar(100)`, `user_id`, `workspace_id NULL`, `request_hash bytea`, `response_status smallint`, `response_body jsonb`, `created_at`, `expires_at`. `UNIQUE (user_id, key)`. Expurgo após 24 h.

**`infra.feature_flags`** — `key varchar(60) PK`, `description`, `enabled_default boolean`, `created_at`. Seed: `OpenFinance`, `AI`, `DebtPlannerV2`, `FamilySharing`, `InvestmentModule`.

**`infra.feature_flag_overrides`** — `id`, `flag_key FK`, `scope CHECK IN ('workspace','user','plan')`, `scope_id uuid`, `enabled boolean`, `created_at`, `created_by_user_id`. `UNIQUE (flag_key, scope, scope_id)`.

**`infra.data_protection_keys`** — estrutura padrão do `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` (`id int PK`, `friendly_name`, `xml`).

**`infra.product_events`** — analytics de produto **pseudonimizado**: `id`, `occurred_at`, `event_name varchar(60)`, `workspace_hash bytea`, `properties jsonb` (sem valores financeiros nem descrições — BR-LGPD-004).

## 6. Consultas críticas e índices de suporte

| Consulta | Índice |
|---|---|
| Saldo de conta (BR-ACC-004) | `transactions (workspace_id, account_id, date)` parcial |
| Despesas do mês por categoria / orçamento | `transactions (workspace_id, competence_date, category_id)` + `transaction_splits (workspace_id, category_id)` |
| Contas a pagar e projeção | `transactions (workspace_id, date) WHERE status='pending'` |
| Fatura e limite | `transactions (workspace_id, credit_card_invoice_id)`, `(workspace_id, credit_card_id)` |
| Materialização de recorrência | `recurring_transactions (status, materialized_until)` |
| Dunning | `subscriptions (status, grace_ends_at)` |
| Webhook idempotente | `inbox_webhook_events UNIQUE (provider, event_id)` |
| Outbox | `outbox_messages (next_attempt_at) WHERE processed_at IS NULL` |

Saldo é **calculado** (não armazenado) no MVP. Se medições mostrarem necessidade, introduzir tabela `account_daily_balances` mantida por job/trigger (decisão futura com ADR).

## 7. Volume estimado

Premissa: workspace ativo típico gera 80–250 transações/mês → ~3.000/ano; 10 anos ≈ 30.000 linhas por workspace. 50.000 workspaces ≈ 1,5 bi linhas em 10 anos — **não** é problema no MVP. Particionamento de `ledger.transactions` por `hash(workspace_id)` e de `audit.audit_logs` por mês (range em `occurred_at`) são reavaliados ao ultrapassar ~100 milhões de linhas.

## 8. Estratégia de soft delete e retenção

| Tabela | Estratégia |
|---|---|
| transactions, accounts (sem movimento), credit_cards (sem movimento), installment_plans, recurring_transactions, budgets, goals, goal_contributions, debts, debt_payments, debt_plans, assets, liabilities, attachments, workspaces | Soft delete [S]; expurgo físico após 30 dias (BR-DEL-002) |
| categories, accounts/cards com movimento | Arquivamento (`archived`/`status`) |
| workspace_members | Status `removed` (histórico de responsabilidade) |
| invitations | Status; expurgo após 90 dias |
| audit_logs, payment_events, subscription_status_history, debt_balance_history, asset_valuations, financial_snapshots | Imutáveis; retenção definida em `12-lgpd.md` |
| payments, subscriptions | Mantidos pelo prazo legal/fiscal (**NEEDS LEGAL VALIDATION**) mesmo após exclusão do workspace; desvinculados de dados financeiros |
| import_rows | Excluídas 30 dias após conclusão do lote |
| inbox_webhook_events | 180 dias |
| outbox_messages processadas | 30 dias |
| idempotency_keys | 24 horas |

Filtro global do EF Core: `!e.IsDeleted && e.WorkspaceId == tenant.WorkspaceId` combinados em um único filtro por entidade (o EF Core 10 permite filtros nomeados múltiplos — **NEEDS VALIDATION** no momento da implementação; caso contrário, um filtro combinado).

## 9. Seed de categorias padrão

Criado por workspace no evento `WorkspaceCreated`. `system_key` estável permite atualizar textos/traduções sem perder o vínculo. Legenda de classe: **E** = Essential, **D** = Discretionary, **DS** = DebtService, **SI** = SavingsInvestment, **O** = Other.

### 9.1 Despesas

| Categoria (classe padrão) | Subcategorias (classe quando difere) |
|---|---|
| Moradia (E) | Aluguel, Condomínio, Prestação do imóvel (DS), IPTU, Energia elétrica, Água e esgoto, Gás, Internet, Telefonia, Manutenção e reparos, Serviços domésticos (D), Móveis e decoração (D) |
| Alimentação (E) | Supermercado, Feira e hortifrúti, Padaria, Restaurantes (D), Delivery (D), Lanches e cafés (D) |
| Transporte (E) | Combustível, Transporte público, Aplicativos de transporte (D), Estacionamento (D), Pedágio, Manutenção do veículo, Seguro do veículo, IPVA e licenciamento, Prestação do veículo (DS) |
| Saúde (E) | Plano de saúde, Medicamentos, Consultas, Exames, Odontologia, Terapia, Academia e esportes (D) |
| Educação (E) | Mensalidade escolar, Faculdade e pós-graduação, Material escolar, Cursos (D), Idiomas (D), Livros (D) |
| Filhos (E) | Creche e babá, Roupas infantis, Atividades extracurriculares (D), Mesada (D), Pensão alimentícia |
| Pets (E) | Ração, Veterinário, Banho e tosa (D), Acessórios (D) |
| Cuidados pessoais (E) | Higiene, Cabeleireiro e barbearia (D), Estética (D) |
| Lazer (D) | Viagens, Passeios, Cinema e shows, Hobbies, Bares |
| Assinaturas (D) | Streaming de vídeo, Música, Software e aplicativos, Clubes de assinatura, Jornais e revistas |
| Compras (D) | Vestuário, Calçados, Eletrônicos, Utilidades domésticas, Presentes |
| Impostos e taxas (E) | Imposto de renda, Tarifas bancárias, Anuidade de cartão (D), Multas (O), Outros impostos |
| Dívidas (DS) | Empréstimos, Financiamentos, Cheque especial, Juros e encargos, Acordos e renegociações |
| Investimentos (SI) | Aportes, Previdência privada, Reserva de emergência |
| Doações (D) | Doações, Dízimo e contribuições |
| Outros (O) | Diversos, Não categorizado |

Observação de modelagem: "Prestação do imóvel/veículo" ficam em Moradia/Transporte para leitura natural do usuário, mas com classe `DebtService`, para que indicadores de dívida as considerem corretamente.

### 9.2 Receitas

| Categoria | Subcategorias |
|---|---|
| Salário | Salário, 13º salário, Férias, Horas extras |
| Trabalho autônomo | Pró-labore, Freelance e serviços, Comissões |
| Bônus e PLR | Bônus, PLR |
| Benefícios | Vale-alimentação e refeição, Auxílios |
| Rendimentos | Juros e dividendos, Aluguéis recebidos |
| Vendas | Venda de bens |
| Reembolsos | Reembolsos |
| Presentes recebidos | Presentes |
| Outras receitas | Diversos |

### 9.3 Sistema (`is_system = true`)

`system.balance_adjustment_in` ("Ajuste de saldo — entrada"), `system.balance_adjustment_out` ("Ajuste de saldo — saída"), `system.transfer` ("Transferência"), `system.card_payment` ("Pagamento de fatura"). Excluídas de relatórios de receita/despesa e de indicadores.

## 10. Política de migrations

1. Migrations EF Core em `src/FinancialApp.Infrastructure/Persistence/Migrations`, uma por mudança coesa, nome em PascalCase descritivo (`AddDebtsModule`).
2. **Nunca** editar migration já aplicada em ambiente compartilhado; criar nova.
3. Constraints que o EF não expressa (check constraints complexos, índices parciais com expressão, `citext`, `pg_trgm`, permissões em `audit_logs`) via `migrationBuilder.Sql(...)` dentro da migration, com comentário.
4. Produção: aplicar via **script idempotente** gerado (`dotnet ef migrations script --idempotent`) ou bundle (`dotnet ef migrations bundle`) no pipeline, **nunca** `Database.Migrate()` automático na inicialização em produção (permitido em Development).
5. Mudanças destrutivas em duas etapas (expand/contract): adicionar → migrar dados → remover em release posterior.
6. Teste de integração aplica todas as migrations em PostgreSQL real (Testcontainers) e roda um teste de "modelo sem alterações pendentes" (`HasPendingModelChanges`).
7. Seeds de catálogo global (planos, feature flags, instituições, comerciantes) via migrations/`HasData` ou seeder idempotente; seed por workspace (categorias) via código da aplicação.

## 11. Row Level Security (avaliação)

Opcional como defesa adicional (ADR-006): políticas `USING (workspace_id = current_setting('app.workspace_id')::uuid)` exigiriam `SET LOCAL` por transação via interceptor de conexão, compatível com pooling apenas dentro de transações explícitas. Não adotado no MVP; reavaliar após estabilização do acesso a dados.
