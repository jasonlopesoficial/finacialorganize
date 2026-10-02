# 25 — Roadmap

> Status: proposta v1 · 2026-10-01. Não é cronograma contratual. Datas são **semanas relativas** a partir do início da Fase 0 e assumem 1 desenvolvedor sênior em tempo integral com apoio de IA. Revisar ao fim de cada release.
> Fontes: Prompt Mestre §57, `docs/ANALYSIS.md` (C1–C12, D1–D10), `26-backlog.md`, `IMPLEMENTATION-PLAN.md`.

## 1. Princípios do roadmap

1. **Vertical antes de horizontal**: cada módulo sai com Domain, Application, Infrastructure, UI, validação, autorização, testes, logging e documentação (Definition of Done do `CLAUDE.md`).
2. **O diferencial entra cedo**: o MVP precisa provar o "GPS Financeiro" (projeção + dívidas + diagnóstico), não só o registro de gastos.
3. **Reduzir o esforço de entrada de dados** o quanto antes (importação OFX/CSV antes do Open Finance).
4. **Billing desacoplado**: `FakePaymentGateway` permite desenvolver tudo enquanto D1 (gateway) e D3 (licença Syncfusion) são resolvidas.
5. **Toda release responde às 5 perguntas** do produto (onde está, para onde vai, o que acontecerá, como melhorar, estou avançando).

## 2. Visão geral das releases

| Release | Objetivo | Público | Duração indicativa |
|---|---|---|---|
| **Fase 0 — Fundação** | Solução, build, banco, CI, building blocks, isolamento de tenant, observabilidade | Equipe | 2 semanas |
| **MVP-α (interno)** | Ciclo financeiro básico completo de ponta a ponta com billing simulado | Equipe + 5–10 testadores convidados | 8 semanas |
| **MVP-β (lançamento)** | Diferenciais mínimos (projeção, dívidas, diagnóstico, importação) + billing real + LGPD + admin | Público pagante (lançamento controlado) | 7 semanas |
| **V1** | Planejamento completo: plano de recuperação, metas, reserva, patrimônio, saúde financeira, insights, "Posso comprar?", relatórios, notificações por e-mail | Base pagante | 10–12 semanas |
| **V2** | Open Finance, IA explicativa, família avançada, simulações avançadas, exportações | Base pagante | 12+ semanas |
| **Futuro** | PWA/mobile, multi-moeda, investimentos com cotação, WhatsApp/push, i18n | — | — |

## 3. Releases em detalhe

### 3.1 Fase 0 — Fundação técnica

- **Objetivo:** base técnica que torna barato e seguro implementar cada módulo vertical.
- **Épicos:** EPIC-024 Platform/Foundation (FIN-102 a FIN-106 parcialmente).
- **Entregas:** solução `.slnx` com 4 projetos + 3 de teste; Central Package Management; Docker Compose (`postgres`); Blazor Web App Interactive Server com Syncfusion; building blocks (`Result`, `Error`, `Money`, `IClock`/`TimeProvider`, `Entity`, `IWorkspaceOwned`); `AppDbContext` com convenções (`snake_case`, `numeric(19,4)`); testes de arquitetura; OpenTelemetry + health checks; CI no GitHub Actions.
- **Critérios de saída:** `dotnet build` e `dotnet test` verdes no CI; testes de arquitetura cobrindo regras de dependência e proibições (`DateTime.Now`, `float/double` em dinheiro, `IgnoreQueryFilters`); app sobe via `docker compose up` + `dotnet run` com health check `Healthy`.
- **Métricas:** tempo de build no CI < 5 min; 100% das regras de arquitetura do `CLAUDE.md` com teste.

### 3.2 MVP-α — Núcleo financeiro (interno)

- **Objetivo:** um usuário consegue criar conta, montar seu workspace (Individual ou Familiar), registrar contas, cartões, receitas, despesas, parcelamentos, recorrências e orçamento, e ver o dashboard do mês — tudo com billing simulado.
- **Épicos:** EPIC-001 Authentication · EPIC-002 Workspace (inclui convite básico — ver C1) · EPIC-003 Subscription (com `FakePaymentGateway`) · EPIC-004 Accounts · EPIC-006 Categories · EPIC-005 Transactions · EPIC-007 Credit Cards · EPIC-009 Recurring · EPIC-008 Budget (básico) · EPIC-027 Dashboard · EPIC-017 Notifications (somente in-app de orçamento) · EPIC-021 (consentimentos/termos).
- **Critérios de saída:**
  - Todos os handlers financeiros com testes de tenant isolation e autorização por papel.
  - Parcelas, faturas e recorrências conferem com fixtures documentadas (`23-testing-strategy.md`).
  - Nenhuma dupla contagem entre compra no cartão e pagamento de fatura (teste dedicado).
  - Dashboard carrega em < 1,5 s (p95) com 5.000 transações no workspace.
- **Métricas:** `OnboardingCompleted`, `FirstAccountCreated`, `FirstTransactionCreated`, `FirstBudgetCreated`; taxa de testadores que registram ≥ 20 transações na primeira semana.

### 3.3 MVP-β — Lançamento

- **Objetivo:** produto vendável que já entrega o "GPS Financeiro" mínimo: saber o que acontecerá nos próximos 90 dias e ter um caminho para sair das dívidas.
- **Épicos:** EPIC-003 Subscription (gateway real, webhooks, dunning, e-mails de trial) · EPIC-012 Cash Flow (30/60/90 dias + déficit futuro + explicação) · EPIC-010 Debts · EPIC-011 Debt Planning (Avalanche × Snowball + aporte extra — ver C2) · EPIC-022 Onboarding & Diagnóstico v0 (ver C3) · EPIC-023 Imports OFX/CSV + categorização por regras (ver C4) · EPIC-020 Administration (básico, sem dados financeiros) · EPIC-021 Privacy/LGPD (exportar e excluir conta) · EPIC-024 (auditoria e outbox).
- **Pré-requisitos bloqueantes:** D1 (gateway) e D2 (unidade de cobrança) decididas; D3 (licença Syncfusion) regularizada; Termos de Uso e Política de Privacidade com validação jurídica; D7 (cloud) definida.
- **Critérios de saída:**
  - Webhooks idempotentes testados com replays e eventos fora de ordem.
  - Fluxo trial → cobrança → ativa → falha → dunning → suspensão validado em sandbox do gateway.
  - Fixtures do §51 do prompt reproduzidas pelos engines (fluxo comprometido; comparação de estratégias com dívida de R$ 15.000).
  - Pentest leve/checklist OWASP ASVS nível 1 concluído (`11-security.md`).
  - Exportação e exclusão de dados funcionando de ponta a ponta.
- **Métricas:** `TrialStarted`, `TrialActivated` (≥ 1 ação de valor em 7 dias), `TrialConverted`, `TrialCanceled`, `FailedPayments`, `FirstDebtPlanCreated`, % de usuários que importaram arquivo.

### 3.4 V1 — Planejamento completo

- **Objetivo:** transformar diagnóstico em plano acompanhado ao longo do tempo.
- **Épicos:** EPIC-011 (liberação de fluxo, personalizada, aporte pontual, plano salvo, **Plano de Recuperação Financeira**) · EPIC-014 Financial Health (indicadores + histórico; score versionado ao final) · EPIC-015 Insights (básicos) · EPIC-013 Goals · EPIC-026 Patrimônio & Reserva · EPIC-025 "Posso comprar?" · EPIC-016 Reports · EPIC-017 Notifications (preferências + e-mail) · EPIC-012 (projeção 6/12 meses) · EPIC-023 (Excel) · EPIC-027 (modo recuperação no dashboard) · EPIC-002 (transferência de propriedade) · EPIC-005 (anexos, divisão).
- **Critérios de saída:** metodologia de saúde financeira publicada e versionada (`18-financial-health.md`); toda recomendação com "Como chegamos nesse resultado?"; snapshots mensais gerados por job; revisão jurídica da linguagem de recomendações (C12).
- **Métricas:** retenção M1/M3, churn mensal, % de workspaces com plano de dívidas ativo, % com meta ativa, evolução média dos indicadores de saúde.

### 3.5 V2 — Conectividade e inteligência

- **Objetivo:** reduzir a zero o esforço de registro e oferecer explicações conversacionais.
- **Épicos:** EPIC-018 Open Finance (via provedor autorizado, consentimento, revogação, sync assíncrona) · EPIC-019 AI Assistant (`IFinancialAssistant`, LLM só explica) · EPIC-015 (insights avançados) · EPIC-002/EPIC-027 (família avançada: responsáveis, visão por membro, rateio) · EPIC-025 (simulações avançadas) · EPIC-016 (exportação CSV/Excel/PDF) · EPIC-014 (score consolidado, se não entregue na V1).
- **Pré-requisitos:** contrato com provedor Open Finance (NEEDS VALIDATION de modelo regulatório), DPA com provedor de IA, feature flags `OpenFinance` e `AI`.
- **Métricas:** % de workspaces conectados, redução de transações manuais, uso do assistente, NPS.

### 3.6 Futuro (sem compromisso)

PWA instalável → app mobile; push e WhatsApp; investimentos com cotação; multi-moeda; internacionalização (en/es); cupons e planos diferenciados; API pública com tokens (OpenIddict); RLS no PostgreSQL se ainda não adotado.

## 4. Dependências entre épicos

```mermaid
flowchart LR
    E24["EPIC-024 Platform"] --> E01["EPIC-001 Authentication"]
    E01 --> E02["EPIC-002 Workspace"]
    E02 --> E03["EPIC-003 Subscription"]
    E02 --> E21["EPIC-021 Privacy/LGPD"]
    E02 --> E04["EPIC-004 Accounts"]
    E02 --> E06["EPIC-006 Categories"]
    E04 --> E05["EPIC-005 Transactions"]
    E06 --> E05
    E05 --> E07["EPIC-007 Credit Cards"]
    E05 --> E09["EPIC-009 Recurring"]
    E05 --> E08["EPIC-008 Budget"]
    E05 --> E27["EPIC-027 Dashboard"]
    E07 --> E27
    E08 --> E27
    E05 --> E23["EPIC-023 Imports"]
    E07 --> E12["EPIC-012 Cash Flow"]
    E09 --> E12
    E05 --> E10["EPIC-010 Debts"]
    E10 --> E11["EPIC-011 Debt Planning"]
    E12 --> E11
    E10 --> E22["EPIC-022 Onboarding e Diagnóstico"]
    E12 --> E22
    E08 --> E17["EPIC-017 Notifications"]
    E12 --> E14["EPIC-014 Financial Health"]
    E10 --> E14
    E14 --> E15["EPIC-015 Insights"]
    E12 --> E25["EPIC-025 Posso comprar"]
    E11 --> E25
    E04 --> E26["EPIC-026 Patrimônio e Reserva"]
    E10 --> E26
    E26 --> E13["EPIC-013 Goals"]
    E05 --> E16["EPIC-016 Reports"]
    E03 --> E20["EPIC-020 Administration"]
    E23 --> E18["EPIC-018 Open Finance"]
    E14 --> E19["EPIC-019 AI Assistant"]
    E15 --> E19
    E11 --> E19
```

**Caminho crítico do MVP:** `Platform → Authentication → Workspace → Accounts/Categories → Transactions → Credit Cards → Recurring → Cash Flow → Debts → Debt Planning → Onboarding/Diagnóstico`.

**Trilha paralela:** `Subscription` (com fake gateway) e `Imports` podem andar em paralelo ao núcleo após `Transactions`.

## 5. Mudanças em relação ao roadmap original (§57)

| Mudança | Original | Proposto | Justificativa |
|---|---|---|---|
| Convite familiar básico | V2 ("Family collaboration") | MVP-α | Usuário escolhe "Familiar" no cadastro; sem convite a escolha não tem efeito (C1). |
| Avalanche × Snowball + aporte extra | V1 (Debt Planner) | MVP-β | É o diferencial central; sem ele o MVP é "mais um tracker" (C2). |
| Diagnóstico inicial v0 | Implícito no onboarding, mas Health só na V1 | MVP-β com 4 indicadores, sem score | Onboarding promete diagnóstico (C3); score exige metodologia validada (C11). |
| Importação OFX/CSV | V1 | MVP-β | Digitação manual é a principal causa de abandono em PFM (C4). Excel fica na V1. |
| Fase 0 explícita | Inexistente | Antes do MVP | Isolamento de tenant, convenções monetárias e CI precisam existir antes do primeiro módulo. |
| Divisão MVP-α/β | MVP único | Dois marcos | Permite validar o núcleo com usuários sem depender de D1/D3 (gateway e licença). |
| Dashboard como épico | Item do MVP sem épico | EPIC-027 | Rastreabilidade de histórias e critérios de aceite. |
| Notificações in-app de orçamento | V1 | MVP-α (mínimo) | Alertas 70/80/90/100% fazem parte do orçamento básico; e-mail e preferências ficam na V1. |
| Plano de Recuperação completo | Não posicionado | V1 | Depende de Health, Debt Planning e Reserva; MVP entrega o diagnóstico e a estratégia de dívidas que o alimentam. |

## 6. Cronograma indicativo

```mermaid
gantt
    title Roadmap indicativo (semanas relativas)
    dateFormat  YYYY-MM-DD
    axisFormat  S%W
    section Fase 0
    Fundação técnica              :f0, 2000-01-03, 2w
    section MVP-α
    Identity e Workspace           :a1, after f0, 2w
    Billing simulado               :a2, after a1, 1w
    Contas, categorias, transações :a3, after a1, 2w
    Cartões, parcelas, faturas     :a4, after a3, 2w
    Recorrências e orçamento       :a5, after a4, 1w
    Dashboard                      :a6, after a5, 1w
    section MVP-β
    Fluxo de caixa 90 dias         :b1, after a6, 2w
    Dívidas e estratégias          :b2, after b1, 2w
    Onboarding e diagnóstico v0    :b3, after b2, 1w
    Importação OFX e CSV           :b4, after a6, 2w
    Billing real e LGPD e Admin    :b5, after b4, 3w
    Estabilização e lançamento     :b6, after b3, 1w
    section V1
    Plano de recuperação e saúde   :v1a, after b6, 5w
    Metas, reserva, patrimônio     :v1b, after b6, 3w
    Posso comprar e relatórios     :v1c, after v1b, 3w
    Insights e notificações e-mail :v1d, after v1a, 3w
    section V2
    Open Finance                   :v2a, after v1d, 8w
    Assistente IA                  :v2b, after v1d, 6w
    Família avançada               :v2c, after v2b, 4w
```

> A data inicial (2000-01-03) é fictícia, usada apenas para que o eixo mostre semanas relativas (S01 = primeira semana da Fase 0). Estimativas devem ser recalibradas ao final da Fase 0 com a velocidade real.

## 7. Gates de decisão

| Gate | Quando | Decisões exigidas |
|---|---|---|
| G0 | Fim da Fase 0 | D5 (jobs), D6 (render mode) confirmadas por spike |
| G1 | Antes do MVP-β | D1, D2, D3, D7, D8, D10; textos jurídicos validados |
| G2 | Antes da V1 | Metodologia de saúde financeira revisada; linguagem de recomendação validada juridicamente (C12) |
| G3 | Antes da V2 | Provedor Open Finance e provedor de IA contratados; RIPD/DPIA atualizado |
