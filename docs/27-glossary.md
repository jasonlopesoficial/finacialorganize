# 27 — Glossário

> Status: rascunho v0.1 · 2026-10-01. Termo pt-BR ↔ identificador em inglês usado no código. Definições financeiras são simplificações para uso no produto, não definições legais.

## 1. Termos financeiros

| Termo (pt-BR) | Identificador | Definição |
|---|---|---|
| Ativo | `Asset` | Bem ou direito com valor econômico (dinheiro, saldo em conta, investimento, imóvel, veículo). |
| Passivo | `Liability` | Obrigação financeira (empréstimo, financiamento, dívida, fatura em aberto). |
| Patrimônio líquido | `NetWorth` | Ativos − Passivos. |
| Receita | `Income` | Entrada de dinheiro que aumenta o resultado (salário, renda extra, rendimentos). |
| Despesa | `Expense` | Saída de dinheiro que reduz o resultado. |
| Transferência | `Transfer` | Movimentação entre contas do mesmo workspace; não é receita nem despesa. |
| Competência | `CompetenceDate` | Mês/data a que o fato econômico pertence (ex.: compra no cartão em outubro tem competência outubro, mesmo paga em novembro). Base de relatórios de gastos e orçamento. |
| Regime de caixa | `CashBasis` | Visão pela data em que o dinheiro efetivamente entra/sai. Base do fluxo de caixa. |
| Data de vencimento | `DueDate` | Data limite de pagamento. |
| Conta a pagar / a receber | `Payable` / `Receivable` | Transação `Pending` com data futura ou vencida. |
| Atrasada | `Overdue` (derivado) | Transação/parcela `Pending` com vencimento anterior a hoje no fuso do workspace. |
| Fatura | `CreditCardInvoice` | Conjunto de lançamentos de um cartão entre dois fechamentos, com data de vencimento. |
| Fechamento (do cartão) | `ClosingDay` | Dia a partir do qual novas compras vão para a fatura seguinte. |
| Melhor dia de compra | — | Dia seguinte ao fechamento; maximiza prazo até o pagamento. |
| Limite | `CreditLimit` | Valor máximo de crédito do cartão; o disponível desconta compras e parcelas futuras. |
| Pagamento mínimo | `MinimumPayment` | Menor valor aceito pelo emissor para não caracterizar inadimplência; o restante financiado gera juros. |
| Rotativo | `RevolvingCredit` | Saldo da fatura não pago integralmente e financiado pelo emissor, geralmente com juros muito altos. Regulamentação vigente (ex.: limites de juros do rotativo) **NEEDS VALIDATION**. |
| Parcelamento | `Installment` / `InstallmentPlan` | Divisão de uma compra/dívida em N parcelas mensais. |
| Parcela | `Installment` | Cada uma das partes de um parcelamento, com número (k de N), valor e vencimento/fatura. |
| Cheque especial | `Overdraft` | Limite de crédito automático em conta corrente; custo elevado. |
| Empréstimo | `Loan` | Crédito com parcelas definidas (pessoal, consignado etc.). |
| Consignado | `PayrollLoan` | Empréstimo com desconto em folha/benefício. |
| Financiamento | `Financing` | Crédito vinculado à aquisição de bem (imóvel, veículo). |
| Dívida | `Debt` | Obrigação com saldo devedor acompanhado pelo motor de dívidas. |
| Saldo devedor | `OutstandingBalance` | Valor ainda devido, sem juros futuros. |
| Taxa de juros | `InterestRate` | Custo do crédito em fração por período (mensal ou anual), armazenada como `numeric(12,8)`. |
| Juros compostos | — | Juros incidindo sobre o saldo acrescido de juros anteriores. Conversão: `(1 + i_m)^12 − 1 = i_a`. |
| CET — Custo Efetivo Total | `EffectiveTotalCost` | Taxa que inclui juros, tarifas, tributos e seguros do crédito, conforme informado pela instituição. |
| Amortização | `Amortization` | Parte do pagamento que reduz o saldo devedor. |
| Antecipação | `Prepayment` | Pagamento antecipado de parcelas/saldo, possivelmente com desconto de juros. |
| Renegociação | `Renegotiation` | Substituição das condições de uma dívida; a dívida original é encerrada e uma nova é criada, preservando histórico. |
| Estratégia Avalanche | `DebtStrategyType.Avalanche` | Quitar primeiro a dívida de maior custo (taxa), pagando o mínimo nas demais. Minimiza juros totais. |
| Estratégia Snowball (bola de neve) | `DebtStrategyType.Snowball` | Quitar primeiro a dívida de menor saldo. Favorece vitórias rápidas e motivação. |
| Liberação de fluxo | `DebtStrategyType.CashFlowRelief` | Priorizar dívidas cuja quitação libera maior valor de parcela mensal por real aplicado. |
| Estratégia personalizada | `DebtStrategyType.Custom` | Ordem de prioridade definida pelo usuário. |
| Aporte extra | `ExtraPayment` | Valor adicional mensal ou pontual aplicado ao plano de dívidas/meta. |
| Plano de dívidas | `DebtPlan` | Estratégia escolhida, com parâmetros, cronograma simulado e acompanhamento. |
| Plano de recuperação | `RecoveryPlan` | Plano em etapas para sair do déficit/dívidas até construir patrimônio. |
| Orçamento | `Budget` / `BudgetItem` | Valor planejado por mês e por categoria/subcategoria. |
| Aderência ao orçamento | `BudgetAdherence` | Proporção de categorias/valores dentro do planejado. |
| Recorrência | `RecurringTransaction` | Regra que gera transações periódicas (aluguel, salário, assinaturas). |
| Despesa essencial | `IsEssential` | Despesa necessária à manutenção básica (moradia, alimentação básica, saúde, transporte, educação). Classificação ajustável pelo usuário. |
| Reserva de emergência | `EmergencyFund` | Valor guardado para imprevistos, medido em meses de despesas essenciais. |
| Meta | `Goal` | Objetivo financeiro com valor alvo, data e contribuições. |
| Contribuição | `GoalContribution` | Valor destinado a uma meta. |
| Fluxo de caixa | `CashFlow` | Entradas e saídas ao longo do tempo. |
| Fluxo de caixa projetado | `CashFlowProjection` | Saldo futuro estimado a partir de eventos conhecidos e previstos. |
| Déficit futuro | `FutureCashDeficit` | Data e valor em que o saldo projetado fica negativo, com o evento causador. |
| Previsão de fechamento do mês | `MonthEndForecast` | Resultado estimado do mês corrente (realizado + previsto). |
| Saúde financeira | `FinancialHealth` | Conjunto de indicadores com metodologia documentada (`18-financial-health.md`). |
| Taxa de poupança | `SavingsRate` | (Receitas − Despesas) / Receitas no período. |
| Endividamento sobre renda | `DebtToIncome` | Saldo total de dívidas / renda anual (ou mensal × 12). |
| Comprometimento de renda | `DebtServiceRatio` | Parcelas de dívidas mensais / renda mensal. |
| Peso das essenciais | `EssentialExpenseRatio` | Despesas essenciais / renda. |
| Cobertura da reserva | `EmergencyFundCoverage` | Reserva / despesas essenciais mensais médias (em meses). |
| Uso do cartão | `CreditCardUtilization` | Faturas e parcelas em aberto / limite total. |
| Margem de fluxo | `CashFlowMargin` | (Renda − despesas − parcelas) / renda. |
| Fase financeira | `FinancialStage` | Fase da jornada (Desorganizado → Independência financeira) calculada por indicadores (`00-vision.md`). |
| Insight | `FinancialInsight` | Observação derivada de dados reais, com evidência e ação sugerida. |
| Snapshot financeiro | `FinancialSnapshot` | Foto periódica (mensal) de saldos, patrimônio e indicadores, para histórico. |
| Ajuste de saldo | `BalanceAdjustment` | Transação técnica para conciliar saldo calculado com saldo real. |
| Estabelecimento normalizado | `NormalizedMerchant` | Nome padronizado do comerciante (ex.: "IFOOD *RESTAURANTE X" → "iFood"). |
| Open Finance Brasil | `OpenFinance` | Ecossistema regulado pelo Banco Central para compartilhamento de dados mediante consentimento. |
| Consentimento | `BankConsent` | Autorização do titular para compartilhamento de dados, com escopo e validade. |

## 2. Termos de produto e SaaS

| Termo (pt-BR) | Identificador | Definição |
|---|---|---|
| Espaço de trabalho | `Workspace` | Unidade que contém os dados financeiros; tipo `Individual` ou `Family`. É o tenant lógico. |
| Membro | `WorkspaceMember` | Vínculo entre usuário e workspace com papel. |
| Papel | `WorkspaceRole` | `Owner`, `Admin`, `Member`, `Viewer`. |
| Proprietário | `Owner` | Membro responsável pelo workspace e pela assinatura. |
| Convite | `Invitation` | Convite por e-mail, de uso único e com expiração, para ingressar no workspace. |
| Usuário | `User` | Pessoa com login próprio; não possui dados financeiros diretamente. |
| Administrador da plataforma | `PlatformAdmin` | Operador do SaaS; sem acesso a dados financeiros por padrão. |
| Assinatura | `Subscription` | Contrato recorrente do workspace com estados `Trialing`, `Active`, `PastDue`, `Suspended`, `Canceled`, `Expired`. |
| Período de teste | `Trial` | 30 dias gratuitos iniciados após aceite do meio de pagamento. |
| Cobrança | `Payment` | Tentativa de cobrança e seu resultado. |
| Evento de pagamento | `PaymentEvent` | Webhook recebido do gateway, armazenado de forma imutável e idempotente. |
| Recuperação de cobrança | `Dunning` | Processo após falha de cobrança: aviso, retentativas, tolerância, limitação e suspensão. |
| Período de tolerância | `GracePeriod` | Prazo após falha em que o acesso segue normal. |
| Gateway de pagamento | `IPaymentGateway` | Abstração para Mercado Pago, Stripe ou outro provedor. |
| Tokenização | — | Substituição dos dados do cartão por um token emitido pelo gateway no navegador. |
| Funcionalidade sinalizada | `FeatureFlag` | Chave que habilita/desabilita recurso globalmente ou por workspace. |
| Onboarding | `Onboarding` | Wizard inicial que coleta o perfil financeiro e gera o diagnóstico. |
| Diagnóstico inicial | `InitialDiagnosis` | Primeira leitura dos indicadores após o onboarding. |
| Modo recuperação | `RecoveryMode` | Variante do dashboard para workspaces com déficit ou dívidas caras/atrasadas. |
| "Posso comprar?" | `PurchaseSimulation` | Simulação do impacto de uma compra, sem gravar dados. |

## 3. Termos técnicos

| Termo | Definição |
|---|---|
| Tenant | Cliente lógico isolado em infraestrutura compartilhada; aqui, o `Workspace`. |
| Multitenancy | Arquitetura em que vários tenants compartilham aplicação e banco com isolamento lógico (`WorkspaceId`). |
| Isolamento de tenant | Garantia de que nenhuma consulta retorna ou altera dados de outro workspace. |
| Global query filter | Filtro do EF Core aplicado automaticamente a todas as consultas de uma entidade. |
| RLS — Row Level Security | Recurso do PostgreSQL que restringe linhas por política; defesa adicional avaliada no ADR-006. |
| Aggregate | Conjunto de entidades tratado como unidade de consistência, com uma raiz. |
| Value Object | Objeto definido por seus valores, imutável (ex.: `Money`). |
| Domain event | Fato relevante ocorrido no domínio (ex.: `DebtPaidOff`). |
| Engine | Componente de cálculo puro e determinístico (ex.: `CashFlowEngine`). |
| Trilha de explicação | Decomposição passo a passo de um resultado de engine, exibida em "Como calculamos?". |
| `EngineVersion` | Versão da metodologia de um engine, registrada junto aos resultados. |
| Result Pattern | Retorno explícito de sucesso/erro (`Result<T>`) sem exceções para fluxo de negócio. |
| Webhook | Notificação HTTP enviada por um serviço externo (gateway) ao backend. |
| Idempotência | Processar o mesmo evento várias vezes produz o mesmo efeito que processá-lo uma vez. |
| Inbox / Outbox | Tabelas para receber eventos externos de forma idempotente (inbox) e publicar efeitos colaterais de forma confiável após o commit (outbox). |
| Circuito (Blazor Server) | Conexão SignalR que mantém o estado da UI interativa no servidor. |
| Interactive Server | Render mode do Blazor em que a interatividade roda no servidor via circuito. |
| Static SSR | Renderização estática no servidor, usada nas páginas de Identity. |
| Soft delete | Marcação lógica de exclusão (`IsDeleted`, `DeletedAt`) preservando histórico. |
| Concorrência otimista | Detecção de edições concorrentes por versão (`xmin` no PostgreSQL). |
| Feature flag | Ver tabela anterior. |
| Correlation ID | Identificador que liga logs e traces de uma mesma operação. |
| ADR | Architecture Decision Record. |
| PAN | Primary Account Number — número completo do cartão; nunca armazenado. |
| PCI DSS | Padrão de segurança de dados de cartões; a tokenização no gateway reduz o escopo. |
| NEEDS VALIDATION | Marca de informação não validada em fonte oficial; não pode virar regra sem verificação. |
