# 01 — Product Requirements Document (PRD)

> Status: rascunho v0.1 · 2026-10-01 · Relacionados: `00-vision.md`, `04-functional-requirements.md`, `25-roadmap.md`, `ANALYSIS.md`.

## 1. Problema

Brasileiros e famílias brasileiras convivem com alto endividamento, uso intenso de cartão de crédito e parcelamentos, cheque especial e renda frequentemente variável. As ferramentas de controle financeiro existentes resolvem bem o **registro do passado**, mas pouco ajudam a:

- enxergar o **futuro** (parcelas, faturas e recorrências que já comprometem os próximos meses);
- **decidir** (posso comprar? qual dívida pagar primeiro? quanto guardar?);
- **sair do vermelho** com um plano concreto e acompanhado;
- organizar finanças **compartilhadas** de uma família com responsabilidades claras.

Consequência típica: o usuário cadastra gastos por algumas semanas, não percebe valor prático e abandona.

## 2. Proposta de valor

> "Saiba onde você está, o que vai acontecer e o que fazer — com números calculados a partir dos seus próprios dados."

Diferenciais:
1. **Fluxo de caixa projetado** com parcelas, faturas, recorrências e dívidas, apontando o dia e a causa de um possível saldo negativo.
2. **Motor de dívidas** com comparação de estratégias (Avalanche, Snowball, liberação de fluxo, personalizada) e simulação de aportes extras.
3. **Plano de recuperação financeira** em etapas, com progresso e indicadores.
4. **"Posso comprar?"**: impacto de uma compra no orçamento, no fluxo e nas metas, mostrado em cenários.
5. **Saúde financeira explicável**: indicadores com metodologia publicada, sem número mágico.
6. **Finanças familiares** com logins individuais e papéis.

## 3. Objetivos

| Objetivo | Indicador | Meta inicial (hipótese a calibrar) |
|---|---|---|
| Ativar rapidamente | % de trials que concluem onboarding em até 24 h | ≥ 60% |
| Gerar valor percebido no trial | % de trials com primeiro diagnóstico gerado | ≥ 50% |
| Converter | Trial → assinatura paga (`TrialConverted / TrialStarted`) | ≥ 35% (trial com cartão) |
| Reter | Churn mensal de assinantes pagos | ≤ 5% |
| Apoiar decisões | % de workspaces ativos com ao menos 1 simulação/mês | ≥ 30% |
| Melhorar saúde financeira | % de workspaces que avançam de `FinancialStage` em 6 meses | ≥ 20% |

Metas são hipóteses de lançamento e devem ser revistas após 3 meses de dados.

## 4. Métricas de produto (eventos)

Os eventos de analytics registram **ocorrências e contagens**, nunca valores financeiros, descrições de transações, nomes de credores ou categorias personalizadas. Identificadores são pseudonimizados (`WorkspaceId` hash) no pipeline de analytics. Detalhes de privacidade em `12-lgpd.md`.

| Evento | Quando | Propriedades permitidas |
|---|---|---|
| `TrialStarted` | Trial criado após meio de pagamento aceito | workspace type, provider |
| `TrialActivated` | Workspace no trial atinge critério de ativação (onboarding + 1 conta + 5 transações) | dias desde início |
| `TrialConverted` | Primeira cobrança aprovada | dias de trial |
| `TrialCanceled` | Cancelamento durante o trial | motivo (lista fechada) |
| `MonthlyRecurringRevenue` | Métrica agregada (não evento por usuário) | — |
| `Churn` | Assinatura passa a `Canceled`/`Expired` após pagamento | meses ativos, motivo |
| `FailedPayments` | Webhook de pagamento rejeitado | tentativa nº, código de erro normalizado |
| `OnboardingCompleted` | Wizard financeiro concluído | objetivos selecionados (lista fechada), faixa de renda **não** |
| `FirstAccountCreated` | Primeira conta financeira | tipo de conta |
| `FirstTransactionCreated` | Primeira transação | origem (manual/importação) |
| `FirstBudgetCreated` | Primeiro orçamento | nº de categorias |
| `FirstDebtPlanCreated` | Primeiro plano de dívidas | estratégia, nº de dívidas |

Métricas de negócio (MRR, churn, falhas de pagamento) são calculadas no painel administrativo a partir das tabelas de assinatura, não dos dados financeiros dos clientes.

## 5. Escopo por release

A divisão é uma proposta e foi ajustada em relação ao prompt original (ver `ANALYSIS.md`, C1–C4). O detalhamento fica em `25-roadmap.md`.

### MVP — "Organizar e enxergar o futuro"
- Autenticação (e-mail confirmado, 2FA opcional para clientes), Workspace Individual/Familiar, convite familiar com papéis básicos.
- Assinatura com trial de 30 dias, `IPaymentGateway` (Fake + gateway real), webhooks idempotentes, dunning básico.
- Onboarding financeiro guiado + **diagnóstico v0** (4 indicadores).
- Contas, categorias padrão e personalizadas, transações (receita, despesa, transferência), parcelamento, recorrência.
- Cartões de crédito com faturas e parcelas futuras.
- Orçamento mensal por categoria com alertas.
- Dívidas (cadastro) + comparação **Avalanche × Snowball** com aporte extra.
- Fluxo de caixa projetado (30/60/90 dias) com detecção de déficit e explicação.
- Dashboard com modo recuperação.
- Painel administrativo mínimo (usuários, workspaces, assinaturas, webhooks), sem acesso a dados financeiros.
- Exportar meus dados e excluir minha conta (LGPD).

### V1 — "Planejar e decidir"
- Importação OFX/CSV/Excel (candidata a antecipação para o fim do MVP).
- Debt Planner completo (liberação de fluxo, personalizada, bônus pontual), Plano de Recuperação.
- Saúde financeira completa (8 indicadores, histórico, score versionado opcional).
- Metas, reserva de emergência, patrimônio e evolução.
- "Posso comprar?".
- Relatórios avançados, notificações por e-mail e in-app com preferências.
- Categorização automática por regras e histórico.
- Projeção de 6 e 12 meses.

### V2 — "Automatizar e aconselhar"
- Open Finance via provedor autorizado.
- Insights avançados.
- Colaboração familiar avançada (responsáveis, visão por membro, rateio).
- Assistente financeiro com IA (explicação de resultados dos engines).
- Simulações avançadas, exportação PDF/Excel, PWA.

## 6. Premissas

- Público inicial: Brasil, pt-BR, BRL; uma moeda por workspace.
- Usuários aceitam informar meio de pagamento para iniciar o trial (hipótese de risco: pode reduzir cadastros; mitigação em `29-risk-register.md`).
- Entrada manual + importação é suficiente até a chegada do Open Finance.
- Preço único de R$ 19,90/mês para Individual e Familiar no lançamento (decisão D10 pendente).
- O gateway escolhido suporta tokenização no front-end e assinatura recorrente com período gratuito. **NEEDS VALIDATION** (D1, D4).

## 7. Restrições

- Stack definida em `CLAUDE.md` (.NET 10, Blazor Interactive Server, Syncfusion, PostgreSQL).
- Licença Syncfusion pendente (D3) — bloqueia produção.
- Nenhum dado de cartão (PAN/CVV) passa pelo servidor.
- Nenhum scraping bancário; Open Finance apenas via participante/provedor autorizado.
- Cálculos financeiros determinísticos; LLM nunca calcula.
- LGPD: privacy by design; bases legais **NEEDS LEGAL VALIDATION**.

## 8. Fora de escopo (por ora)

- Aplicativo mobile nativo.
- Multi-moeda e câmbio.
- Cotação automática de investimentos e recomendação de ativos.
- Contabilidade empresarial, MEI, emissão de nota fiscal para o usuário.
- Pagamento de contas pela plataforma (Pix/boleto).
- Cupons e planos múltiplos (estrutura preparada, sem UI no MVP).
- Comunidade, ranking social ou comparação com outros usuários.

## 9. Questões em aberto

Ver `ANALYSIS.md` §4 (D1–D10). Bloqueantes para o lançamento: D1 (gateway), D2 (unidade de cobrança), D3 (licença Syncfusion).
