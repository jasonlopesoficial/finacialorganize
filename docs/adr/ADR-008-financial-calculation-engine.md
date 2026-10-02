# ADR-008 — Engines de cálculo financeiro determinísticos

- **Status:** Aceito
- **Data:** 2026-10-01

## Context
Projeções, estratégias de dívidas, orçamento e indicadores de saúde são o núcleo de valor e de confiança do produto. Erros ou resultados não reproduzíveis destroem a credibilidade. A IA será usada para explicar, nunca para calcular.

## Decision
- Engines no `Domain/Engines`: `InstallmentEngine`, `RecurrenceEngine`, `BudgetEngine`, `CashFlowEngine`, `DebtEngine`, `FinancialHealthEngine`, `InsightEngine`, `CategorizationEngine`.
- Cada engine é uma **função pura**: recebe um input imutável (records) incluindo a data de referência `asOf`; não acessa banco, relógio, rede nem estado global.
- Retorna `EngineResult<T>` com: resultado, **trilha de cálculo** (`CalculationTrace`: passos, premissas, valores intermediários) para explicabilidade, `EngineVersion` (SemVer) e avisos.
- Aritmética em `decimal`, arredondamento só na materialização (2 casas, `MidpointRounding.AwayFromZero`).
- A Application monta o input a partir do banco (query handler) e pode persistir resultados relevantes com a versão do engine.
- Mudança de fórmula = nova versão do engine + atualização da documentação (`14..18-*.md`) + testes com fixtures.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Engines puros no Domain (escolhida) | Testáveis, reproduzíveis, auditáveis, explicáveis | Montagem do input exige queries cuidadosas |
| Cálculo em SQL/stored procedures | Desempenho | Difícil testar e versionar; lógica dividida |
| Cálculo dentro dos handlers | Simples no início | Mistura I/O com regra; difícil reutilizar em simulações |
| LLM calculando | Flexível | Não determinístico; inaceitável para dinheiro |

## Consequences
- Simulações ("Posso comprar?", aporte extra, bônus) reutilizam os mesmos engines com inputs alterados — nada é gravado.
- Cobertura de testes alta nos engines é critério de aceite (ver `23-testing-strategy.md`).
