# 14 — Motor Financeiro (visão geral dos Engines)

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: [15-debt-engine](15-debt-engine.md), [16-cashflow-engine](16-cashflow-engine.md), [17-budget-engine](17-budget-engine.md), [18-financial-health](18-financial-health.md), [20-ai-architecture](20-ai-architecture.md), ADR-008.

## 1. Princípios (§64 e §65 do Prompt Mestre)

Os cálculos financeiros críticos são **determinísticos, testáveis, reproduzíveis, auditáveis e versionados**. Isso se traduz em quatro regras de implementação:

1. **Funções puras.** Um engine recebe um *input* imutável (records) e devolve um *result* imutável. Não acessa banco, rede, `DateTime.Now`, `Random` nem configuração global.
2. **Data de referência explícita.** Todo input carrega `AsOf` (`DateOnly`, calculado no fuso do workspace pela Application via `TimeProvider`). O mesmo input produz sempre o mesmo resultado.
3. **Explicação junto com o número.** Todo resultado traz uma `ExplanationTrace` (como chegamos aqui), a lista de `Assumptions` (premissas) e a `EngineVersion`.
4. **LLM nunca calcula.** A IA ([20-ai-architecture](20-ai-architecture.md)) só recebe o resultado estruturado e o narra.

Localização: `src/FinancialApp.Domain/Engines/<EngineName>/`. Os engines dependem apenas de tipos do Domain (`Money`, `DateOnly`, enums).

## 2. Catálogo de engines

| Engine | Pergunta que responde | Entrada principal | Saída principal | Fase |
|---|---|---|---|---|
| `InstallmentEngine` | Como uma compra parcelada se distribui no tempo? | valor, nº parcelas, 1ª data, regras de fatura | lista de parcelas (número, valor, competência, fatura) | MVP |
| `RecurrenceEngine` | Quando ocorrem as próximas contas/receitas recorrentes? | regra de recorrência, janela | ocorrências (datas, valores) | MVP |
| `CreditCardInvoiceEngine` (parte do Installment) | Em qual fatura cai uma compra? | data da compra, dia de fechamento, dia de vencimento | competência da fatura, data de fechamento e de vencimento | MVP |
| `BudgetEngine` | Quanto já usei do orçamento? | itens de orçamento, transações por competência | planejado/realizado/restante/%/alertas | MVP |
| `CashFlowEngine` | O que acontecerá com meu saldo? | saldos, eventos futuros | série diária/mensal, déficits, explicação | MVP (básico) / V1 |
| `DebtEngine` | Quando saio das dívidas e quanto pago? | dívidas, orçamento mensal, estratégia, aportes | cronograma, data de quitação, juros, economia | MVP (Avalanche × Snowball) / V1 |
| `PurchaseSimulator` ("Posso comprar?") | Qual o impacto desta compra? | compra simulada + inputs de CashFlow/Budget/Debt/Goal | comparação base × com compra | V1 |
| `GoalEngine` | Quanto preciso guardar por mês? | alvo, saldo atual, data, rendimento assumido | contribuição necessária, data projetada | V1 |
| `EmergencyFundEngine` | Qual é minha reserva ideal e quanto falta? | despesas essenciais médias, meses-alvo | alvo, cobertura atual, progresso | V1 (cobertura no MVP) |
| `NetWorthEngine` | Quanto tenho de patrimônio líquido? | ativos, passivos | `NetWorth = Assets − Liabilities` + composição | V1 |
| `FinancialHealthEngine` | Como está minha saúde financeira? | agregados mensais | indicadores classificados (+ score opcional) | MVP (v0, 4 indicadores) / V1 |
| `RecoveryPlanEngine` | Qual o caminho para melhorar? | indicadores + dívidas + reserva | etapas, ações, prazos, critérios | V1 |
| `FinancialInsightEngine` | O que mudou e merece atenção? | séries históricas agregadas | insights com evidências numéricas | V1 / V2 |
| `TransactionCategorizationEngine` | Qual categoria desta transação? | descrição, valor, regras, histórico | sugestão + confiança + motivo | V1 (importação) |

## 3. Contrato comum

```csharp
namespace FinancialApp.Domain.Engines;

public interface IFinancialEngine<in TInput, TOutput>
    where TInput : EngineInput
{
    EngineVersion Version { get; }
    EngineResult<TOutput> Calculate(TInput input);
}

public abstract record EngineInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency);               // "BRL" no MVP

public sealed record EngineVersion(string Engine, int Major, int Minor)
{
    public override string ToString() => $"{Engine}/{Major}.{Minor}";
}

public sealed record EngineResult<T>(
    T Value,
    EngineVersion Version,
    ExplanationTrace Explanation,
    IReadOnlyList<Assumption> Assumptions,
    IReadOnlyList<EngineWarning> Warnings);

public sealed record Assumption(string Code, string Description, string? Value = null);
// Ex.: ("INCOME_RECURRING", "Salário considerado recorrente no dia 5", "5.000,00")

public sealed record EngineWarning(string Code, WarningSeverity Severity, string Message);
public enum WarningSeverity { Info, Attention, Critical }

public sealed record ExplanationTrace(IReadOnlyList<ExplanationStep> Steps);

public sealed record ExplanationStep(
    int Order,
    string Code,                 // chave estável p/ localização e IA. Ex.: "CURRENT_BALANCE"
    string Label,                // texto pt-BR padrão (localizável)
    ExplanationOperator Operator,
    decimal? Amount,
    string? Reference = null);   // ex.: id do evento/dívida/transação que originou o passo

public enum ExplanationOperator { Start, Add, Subtract, Multiply, Divide, Equals, Note }
```

Regras do contrato:

- **Inputs imutáveis**: `record` com `IReadOnlyList<T>`; o Application nunca passa entidades EF para engines (apenas *snapshots* em forma de record).
- **Valores**: `decimal`; arredondamento só na materialização (2 casas, `MidpointRounding.AwayFromZero`), conforme CLAUDE.md §5.
- **Falha de negócio** não lança exceção: vira `EngineWarning` (ex.: `DEBT_NEVER_PAID_OFF`). Input inválido (ex.: parcelas ≤ 0) é barrado antes, pelo validador da Application; o engine ainda faz `Guard` e lança `ArgumentException` (erro de programação).
- **Limites**: todo laço tem teto explícito (ex.: 600 meses no DebtEngine, 400 dias na projeção diária).

## 4. Como a Application monta os inputs

```mermaid
sequenceDiagram
    autonumber
    participant UI as Blazor / API
    participant H as Query Handler (Application)
    participant R as Read Repositories (Infrastructure)
    participant E as Engine (Domain)
    participant S as SnapshotStore (opcional)
    UI->>H: GetCashFlowProjection(workspaceId, horizon)
    H->>H: AsOf = hoje no fuso do workspace (TimeProvider)
    H->>R: saldos, recorrências, parcelas, faturas, dívidas (filtrados por WorkspaceId)
    R-->>H: records de leitura (sem tracking)
    H->>E: Calculate(CashFlowInput)
    E-->>H: EngineResult<CashFlowProjection>
    opt resultado relevante para auditoria
        H->>S: salvar input hash + resultado + versão
    end
    H-->>UI: Result<CashFlowProjectionDto>
```

- O handler é o único lugar que conhece o banco; o engine conhece só o input.
- Consultas de leitura usam `AsNoTracking()` e projeções diretas para records.
- Um *InputBuilder* por engine (`CashFlowInputBuilder`, `DebtPlanInputBuilder`...) centraliza a montagem e é testado com integração (Testcontainers).
- Engines compostos (ex.: `PurchaseSimulator`) chamam outros engines **dentro do Domain**, passando inputs derivados; não voltam ao banco.

## 5. Versionamento

- `EngineVersion` segue `Major.Minor`: **Minor** para correções que não mudam resultados em cenários válidos (ex.: texto de explicação); **Major** quando o mesmo input pode gerar resultado numérico diferente.
- Mudança de Major exige: changelog em `docs/14-financial-engine.md#changelog`, atualização dos fixtures de teste e, se houver score publicado ao usuário (saúde financeira), aviso de mudança de metodologia.
- Resultados persistidos guardam a versão com que foram gerados; nunca são recalculados silenciosamente.

## 6. Snapshots para auditoria e reprodutibilidade

Nem todo cálculo precisa ser persistido (a projeção de fluxo de caixa é recalculada a cada acesso). Persistimos quando o resultado vira **compromisso ou histórico**:

| Caso | Tabela | O que guardar |
|---|---|---|
| Plano de dívidas salvo pelo usuário | `debt_plans` | estratégia, parâmetros, `engine_version`, `input_hash`, resumo do resultado, cronograma (jsonb) |
| Indicadores mensais de saúde | `financial_snapshots` | mês, indicadores, `engine_version`, agregados usados |
| Diagnóstico inicial do onboarding | `financial_snapshots` (tipo `Diagnostic`) | idem |
| Plano de recuperação | `recovery_plans` | etapas, critérios, versão |

- `input_hash` = SHA-256 do input serializado de forma canônica (JSON com chaves ordenadas, decimais invariantes). Permite verificar se um recálculo usa exatamente os mesmos dados.
- O input completo **não** é armazenado por padrão (minimização — LGPD); apenas o resumo e o hash. Para depuração em suporte, o input pode ser reconstruído a partir do histórico de transações até `AsOf`.
- `FinancialSnapshot` mensal é gerado por job no 1º dia do mês seguinte (fuso do workspace) e alimenta a evolução histórica (patrimônio, indicadores).

## 7. Explicabilidade ("Como chegamos nesse resultado?")

Toda tela que mostra um número calculado oferece um painel **"Como calculamos"** (progressive disclosure: `SfTooltip` para o resumo, `SfDialog` para o detalhe) renderizado a partir da `ExplanationTrace`:

```
Saldo atual nas contas ........................  2.150,00
+ Receitas previstas até 18/12 ................  5.000,00
− Contas previstas até 18/12 ..................  4.550,00
− Faturas de cartão até 18/12 .................  2.300,00
− Parcelas de empréstimos até 18/12 ...........    700,00
= Saldo projetado em 18/12 ....................   −400,00 (ver exemplo em 16-cashflow-engine)
Premissas: salário recorrente no dia 5; sem receitas variáveis.
```

Regras de linguagem: "projetado", "estimado", "se as premissas se mantiverem". Nunca "você terá", "garantido".

## 8. Organização de código proposta

```
FinancialApp.Domain/Engines/
  Common/            EngineResult, ExplanationTrace, Assumption, Rounding, MoneyMath
  Installments/      InstallmentEngine, InvoiceCycleCalculator
  Recurrence/        RecurrenceEngine, RecurrenceRule
  Budget/            BudgetEngine
  CashFlow/          CashFlowEngine, CashFlowEvent, DeficitDetector
  Debt/              DebtEngine, Strategies/ (Avalanche, Snowball, CashFlowRelease, Custom)
  Simulation/        PurchaseSimulator
  Goals/             GoalEngine, EmergencyFundEngine
  NetWorth/          NetWorthEngine
  Health/            FinancialHealthEngine, Indicators/, FinancialStageClassifier
  Recovery/          RecoveryPlanEngine
  Insights/          FinancialInsightEngine, Rules/
  Categorization/    TransactionCategorizationEngine, MerchantNormalizer
```

## 9. Assinaturas resumidas (detalhes em cada documento)

```csharp
public sealed record InstallmentInput(Guid WorkspaceId, DateOnly AsOf, string Currency,
    decimal TotalAmount, int InstallmentCount, DateOnly PurchaseDate,
    CardCycle? Card) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record CardCycle(int ClosingDay, int DueDay);

public sealed record InstallmentLine(int Number, decimal Amount, DateOnly CompetenceDate,
    DateOnly? InvoiceClosingDate, DateOnly DueDate);

public sealed record RecurrenceInput(Guid WorkspaceId, DateOnly AsOf, string Currency,
    RecurrenceRule Rule, DateOnly WindowStart, DateOnly WindowEnd) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record RecurrenceRule(RecurrenceFrequency Frequency, int Interval, DateOnly StartDate,
    DateOnly? EndDate, int? MaxOccurrences, int? DayOfMonth, DayOfWeek? DayOfWeek, decimal Amount);

public enum RecurrenceFrequency { Weekly, Monthly, Quarterly, Yearly, Custom }
```

Regras-chave de datas (ver fixtures em [23-testing-strategy](23-testing-strategy.md)):

- **Dia inexistente no mês** (ex.: 31 em fevereiro): usa o **último dia do mês**, sem "deriva" — a ocorrência seguinte volta a cair no dia 31 (31/01 → 28/02 → 31/03).
- **Fatura**: compra **no dia do fechamento ou depois** cai na fatura seguinte. Fechamento no dia 31 vira o último dia do mês. Vencimento ocorre no mês seguinte ao fechamento quando `DueDay ≤ ClosingDay`, senão no mesmo mês. *NEEDS VALIDATION*: emissores tratam a "data de melhor compra" de formas diferentes; permitir ao usuário ajustar a fatura de uma compra manualmente.
- **Parcelas**: valor = `round(total / n, 2)`; a diferença de centavos vai para a **primeira** parcela (1.000,00 em 3x → 333,34 + 333,33 + 333,33).

## 10. Changelog

| Versão | Data | Mudança |
|---|---|---|
| todos 1.0 | — | Versão inicial (a ser registrada na implementação) |
