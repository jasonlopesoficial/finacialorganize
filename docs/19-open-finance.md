# 19 — Open Finance e Importação de Arquivos

> Status: planejamento (2026-10-01). Open Finance é **V2**; importação CSV/OFX/Excel é antecipada para o fim do MVP / início da V1 (ver [ANALYSIS](ANALYSIS.md) C4). ADR relacionado: ADR-010 (abstração Open Finance).
> Proibições absolutas: **sem scraping de internet banking**, **sem coleta ou armazenamento de credenciais bancárias** (usuário, senha, token de banco).

## 1. Contexto do ecossistema Open Finance Brasil

O que foi possível confirmar em fontes públicas:

- O Open Finance Brasil é regulado pela **Resolução Conjunta nº 1, de 4 de maio de 2020** (CMN/BCB), e alterações posteriores. Fonte: https://normativos.bcb.gov.br/Lists/Normativos/Attachments/51028/Res_Conj_0001_v4_P.pdf
- A participação direta é de **instituições autorizadas a funcionar pelo Banco Central** (financeiras, de pagamento e demais autorizadas), em papéis como **transmissora de dados**, **receptora de dados**, **detentora de conta** e **iniciadora de transação de pagamento (ITP)**.
- A regulação permite que participantes firmem **contratos de parceria com entidades não autorizadas** para compartilhamento de dados cadastrais e transacionais, permanecendo a responsabilidade regulatória com a instituição participante (referência ao art. 36 da Resolução Conjunta nº 1/2020 em análises públicas). **NEEDS LEGAL VALIDATION** do artigo e das condições.
- A **Resolução Conjunta nº 7/2023** (26/10/2023) alterou regras de consentimento: retirou o prazo máximo fixo de 12 meses (o prazo deve ser compatível com a finalidade) e simplificou a renovação diretamente na instituição receptora. Fonte: https://agenciagov.ebc.com.br/noticias/202310/bc-simplifica-renovacao-de-consentimentos-no-open-finance-e-amplia-prazo-de-validade-do-compartilhamento — **NEEDS VALIDATION** do texto normativo consolidado vigente.
- Fases do programa (dados abertos de produtos → dados cadastrais e transacionais de clientes → iniciação de pagamentos → demais produtos como investimentos, seguros, câmbio): descrição geral em https://openfinancebrasil.org.br/perguntas-frequentes/ — **NEEDS VALIDATION** do escopo atual de cada fase (o site retornou 403 a acesso automatizado).

### 1.1 Implicação para o produto

O FinancialApp **não é instituição autorizada** pelo BCB. Caminhos possíveis:

| Opção | Descrição | Vantagens | Desvantagens |
|---|---|---|---|
| A. Parceiro agregador/receptor autorizado (ou que atua via instituição autorizada) | Contratar provedor que já é receptor de dados ou atua em parceria com um (ex.: Pluggy, Belvo — **recursos e enquadramento NEEDS VALIDATION** por contrato) | Tempo de mercado; widget de consentimento pronto; cobertura de instituições | Custo por conexão; dependência do fornecedor; responsabilidade compartilhada a definir em contrato |
| B. Tornar-se instituição autorizada | Obter autorização do BCB e participar diretamente | Controle total | Custo e prazo regulatórios incompatíveis com o estágio do produto |

**Recomendação: Opção A**, atrás da abstração `IBankConnectionProvider`, com due diligence do fornecedor exigindo: (1) uso exclusivo de APIs do Open Finance Brasil para os dados compartilhados (sem scraping), (2) enquadramento regulatório documentado, (3) DPA (acordo de tratamento de dados) compatível com a LGPD, (4) hospedagem/transferência internacional declaradas.

> Alguns agregadores no mercado oferecem também conectores por credenciais (scraping) para instituições fora do Open Finance. **Esses conectores são proibidos neste produto** e devem ser desativados contratualmente/por configuração.

## 2. Abstração `IBankConnectionProvider`

```csharp
public interface IBankConnectionProvider
{
    BankProvider Provider { get; }

    // Inicia o fluxo de consentimento; retorna URL/token para o widget do provedor (redirect à instituição).
    Task<Result<ConnectionStart>> ConnectInstitutionAsync(ConnectInstitutionRequest request, CancellationToken ct);

    // Conclui após retorno do usuário (callback) e persiste a conexão.
    Task<Result<ExternalConnection>> CompleteConnectionAsync(CompleteConnectionRequest request, CancellationToken ct);

    Task<Result<ConsentInfo>> RefreshConsentAsync(string externalConnectionId, CancellationToken ct);
    Task<Result> RevokeConsentAsync(string externalConnectionId, CancellationToken ct);

    Task<Result<IReadOnlyList<ExternalAccount>>> SyncAccountsAsync(string externalConnectionId, CancellationToken ct);
    Task<Result<SyncPage<ExternalTransaction>>> SyncTransactionsAsync(string externalAccountId, SyncCursor cursor, CancellationToken ct);
    Task<Result<IReadOnlyList<ExternalCreditCard>>> SyncCreditCardsAsync(string externalConnectionId, CancellationToken ct);
    Task<Result<IReadOnlyList<ExternalLoan>>> SyncLoansAsync(string externalConnectionId, CancellationToken ct);
    Task<Result<IReadOnlyList<ExternalInvestment>>> SyncInvestmentsAsync(string externalConnectionId, CancellationToken ct);

    Result<BankWebhookEvent> ParseAndVerifyWebhook(WebhookRequest request);
}
```

Regras:
- DTOs canônicos (`ExternalTransaction { ExternalId, Date, Amount, Direction, Description, MerchantName?, Category?, Raw }`), nunca tipos do provedor fora da Infrastructure.
- Tokens de acesso do provedor (quando existirem) armazenados **criptografados** com Data Protection ([11-security §12](11-security.md)). Nunca credenciais bancárias.
- `FakeBankConnectionProvider` para desenvolvimento e testes.

## 3. Modelo de dados

```mermaid
erDiagram
    WORKSPACE ||--o{ BANK_CONNECTION : "possui"
    BANK_CONNECTION ||--o{ BANK_CONSENT : "histórico"
    BANK_CONNECTION ||--o{ BANK_ACCOUNT : "expõe"
    BANK_ACCOUNT |o--o| ACCOUNT : "vincula a conta interna"
    BANK_CONNECTION ||--o{ BANK_SYNC_RUN : "executa"

    BANK_CONNECTION {
        uuid id PK
        uuid workspace_id FK
        text provider
        text external_connection_id
        text institution_code
        text institution_name
        text status
        bytea encrypted_access_token
        timestamptz last_synced_at
        timestamptz next_sync_at
        uuid created_by_user_id
    }
    BANK_CONSENT {
        uuid id PK
        uuid workspace_id FK
        uuid bank_connection_id FK
        text external_consent_id
        text[] permissions
        timestamptz granted_at
        timestamptz expires_at
        timestamptz revoked_at
        text revoked_by
        uuid granted_by_user_id
    }
    BANK_ACCOUNT {
        uuid id PK
        uuid workspace_id FK
        uuid bank_connection_id FK
        text external_account_id
        text type
        text display_name
        text masked_number
        uuid linked_account_id FK
        uuid linked_credit_card_id FK
    }
    BANK_SYNC_RUN {
        uuid id PK
        uuid workspace_id FK
        uuid bank_connection_id FK
        text scope
        text status
        int imported_count
        int duplicate_count
        text sync_cursor
        timestamptz started_at
        timestamptz finished_at
        text error_code
    }
```

Estados de `BankConnection.Status`: `Pending` → `Active` → (`ConsentExpiring` → `Active` | `Expired`) | `Revoked` | `Error`.

Transações sincronizadas viram `Transaction` comuns com `Source = OpenFinance`, `ExternalId`, `BankAccountId`; edição do usuário (categoria, notas) é preservada nas próximas sincronizações (o sync não sobrescreve campos editados pelo usuário).

## 4. Open Finance Flow

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuário (Owner/Admin)
    participant App as FinancialApp
    participant P as Provedor agregador
    participant I as Instituição (transmissora)
    participant J as Jobs de sincronização
    participant DB as PostgreSQL

    U->>App: "Conectar banco" (aceita consentimento interno OpenFinance)
    App->>DB: ConsentRecord(OpenFinance, versão)
    App->>P: ConnectInstitution (escopo de permissões, finalidade)
    P-->>App: URL/token do fluxo de consentimento
    App-->>U: Redireciona/abre widget
    U->>I: Autentica no ambiente da instituição e autoriza o compartilhamento
    I-->>P: Consentimento autorizado
    P-->>App: Callback / webhook (conexão ativa)
    App->>DB: BankConnection=Active, BankConsent, AuditLog
    App->>J: Enfileira sincronização inicial
    J->>P: SyncAccounts / SyncTransactions (paginado)
    P-->>J: Dados normalizados
    J->>DB: Upsert BankAccount, dedup de Transactions e registro de BankSyncRun
    J-->>U: Notificação "N lançamentos importados, M para revisar"
    Note over U,App: Revogação: U → App → RevokeConsent → P, status Revoked e sync interrompido
```

## 5. Sincronização assíncrona

- Jobs Hangfire: `InitialBankSyncJob` (após conexão), `ScheduledBankSyncJob` (periodicidade a definir conforme custo/limites do provedor — proposta: 1×/dia + sob demanda com limite), `BankWebhookProcessorJob` (eventos do provedor), `ConsentExpiryCheckJob` (avisar 7 dias antes de `ExpiresAt`).
- Cursor por conta (`sync_cursor`), janela de sobreposição (re-buscar últimos 7 dias para capturar lançamentos que mudaram de pendente para efetivado).
- Idempotência por `(workspace_id, bank_account_id, external_id)` único em `transaction` quando `source = OpenFinance`.
- Falhas: retry exponencial; após N falhas → `Error` + notificação "reconecte sua conta".
- Limites e custos do provedor configuráveis por feature flag `OpenFinance`.

## 6. Deduplicação com lançamentos manuais e importados

Quando um lançamento sincronizado chega, procurar candidatos no mesmo workspace:

| Critério | Peso |
|---|---|
| Mesma conta interna vinculada | obrigatório |
| Mesmo valor (exato) e mesma direção | obrigatório |
| Data dentro de ±3 dias | obrigatório |
| Similaridade de descrição normalizada (merchant normalization) | desempate |
| Lançamento existente sem `ExternalId` (manual/importado) | requisito para casar |

Resultado:
- **1 candidato forte** → vincula (`ExternalId` atribuído ao lançamento existente; status passa a `Paid` se estava `Pending`), registrado no `BankSyncRun`.
- **Vários candidatos ou similaridade baixa** → cria item na **fila de revisão** ("Isto é o mesmo que...?"), nunca decide sozinho.
- **Nenhum** → cria transação nova (categorizada pelo `TransactionCategorizationEngine`).

## 7. Importação de arquivos (CSV / OFX / Excel)

Disponível antes do Open Finance. Permissão: Owner/Admin ([11-security §7](11-security.md)). Limites de upload em [11-security §13](11-security.md).

### 7.1 Fluxo

```mermaid
flowchart LR
    A["Upload do arquivo"] --> B["Leitura e detecção de formato"]
    B --> C["Preview das primeiras linhas"]
    C --> D["Mapeamento de colunas (CSV/Excel)"]
    D --> E["Normalização: datas, valores, sinal"]
    E --> F["Categorização automática"]
    F --> G["Detecção de duplicados"]
    G --> H["Revisão pelo usuário"]
    H --> I["Confirmação"]
    I --> J["Importação em lote + ImportBatch"]
    J --> K["Resumo + desfazer lote"]
```

### 7.2 Regras

| Etapa | Regra |
|---|---|
| Formato | OFX 1.x (SGML) e 2.x (XML, `DtdProcessing.Prohibit`); CSV com detecção de delimitador (`;`, `,`, tab) e encoding (UTF-8, Windows-1252/ISO-8859-1 comuns em bancos brasileiros); XLSX (primeira planilha ou escolhida). |
| Destino | Usuário escolhe a **conta** ou **cartão** de destino antes do preview. |
| Mapeamento | CSV/Excel: usuário mapeia Data, Descrição, Valor (ou Débito/Crédito separados), opcional Categoria. Mapeamento salvo como **perfil de importação** reutilizável por conta. OFX dispensa mapeamento (`DTPOSTED`, `TRNAMT`, `MEMO`/`NAME`, `FITID`). |
| Normalização | Datas em `dd/MM/yyyy` (padrão BR) com opção de formato; valores com vírgula decimal e ponto de milhar; sinal negativo ou colunas separadas definem a direção; trim e normalização Unicode da descrição. |
| Categorização | `TransactionCategorizationEngine`: regras do workspace → histórico (mesma descrição normalizada já categorizada) → regras padrão (ex.: UBER → Transporte). Mostra origem da sugestão. |
| Duplicidade | Ver §7.3. |
| Revisão | Linhas com ambiguidade (duplicado provável, categoria desconhecida, data/valor inválido) ficam destacadas; usuário pode excluir linhas, alterar categoria, marcar "não é duplicado". **Nunca importar automaticamente quando houver ambiguidade.** |
| Confirmação | Cria `ImportBatch { id, workspace_id, account_id/credit_card_id, file_name, format, row_count, imported_count, skipped_count, created_by_user_id, created_at }`; transações com `Source = Import` e `ImportBatchId`. |
| Desfazer | Exclusão do lote inteiro permitida por 7 dias (soft delete dos lançamentos do lote ainda não editados). |
| Auditoria | `ImportCompleted`, `ImportUndone` no `AuditLog`. |
| Arquivo | Excluído do storage após conclusão (máx. 7 dias). |

### 7.3 Hash de duplicidade

- **OFX**: chave primária natural `FITID` por conta → `import_fingerprint = SHA-256(workspace_id | account_id | "ofx" | FITID)`. Se o banco não gerar `FITID` estável (NEEDS VALIDATION por banco), cair para o hash de conteúdo.
- **Hash de conteúdo** (CSV/Excel/OFX sem FITID): `SHA-256(workspace_id | account_id | date ISO | amount com 2 casas | direction | descrição normalizada (maiúsculas, sem acentos, espaços colapsados, sem dígitos de autenticação/NSU))`.
- Transações idênticas legítimas no mesmo dia (ex.: dois cafés de R$ 8,00): o hash recebe sufixo de **ocorrência** dentro do arquivo (`#1`, `#2`) para não descartar a segunda; contra a base, conta-se quantas já existem com o mesmo hash base.
- Classificação na revisão: `Exact` (mesmo fingerprint já importado → desmarcado por padrão), `Probable` (mesmos valor/conta, data ±3 dias, descrição similar → requer decisão), `New`.
- Índice: `UNIQUE (workspace_id, import_fingerprint)` parcial `WHERE import_fingerprint IS NOT NULL AND is_deleted = false`.

## 8. Segurança e LGPD

- Consentimento interno `OpenFinance` versionado ([12-lgpd §6](12-lgpd.md)) **além** do consentimento no ecossistema.
- Revogação disponível no app (`RevokeConsent`) e refletida por webhook quando revogada na instituição.
- Após revogação, usuário escolhe manter ou excluir dados já sincronizados.
- Logs nunca contêm tokens nem conteúdo de transações.
- Escopo mínimo de permissões solicitado (só o que o produto usa).

## 9. Pendências

| Item | Status |
|---|---|
| Escolha do provedor e seu enquadramento regulatório | NEEDS DECISION + NEEDS LEGAL VALIDATION |
| Texto consolidado vigente da Resolução Conjunta nº 1/2020 (art. 36, parcerias) e da nº 7/2023 (prazo de consentimento) | NEEDS LEGAL VALIDATION |
| Escopo atual das fases (cartões, empréstimos, investimentos disponíveis via receptora) | NEEDS VALIDATION |
| Estabilidade do `FITID` por banco brasileiro | NEEDS VALIDATION (testes com extratos reais anonimizados) |
| Custos por conexão/sincronização | NEEDS VALIDATION |
