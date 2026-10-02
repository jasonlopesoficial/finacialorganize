# 04 — Requisitos Funcionais

> Status: rascunho v0.1 · 2026-10-01. Formato: `FR-###` · descrição · release alvo (MVP / V1 / V2).
> Regras de negócio detalhadas ficam em `06-business-rules.md` (`BR-*`); histórias em `26-backlog.md` (`FIN-*`).
> Todo requisito que lê/grava dados financeiros implica autorização por papel e isolamento por `WorkspaceId` (`CLAUDE.md` §4).

## 1. Autenticação e conta de usuário

| ID | Requisito | Release |
|---|---|---|
| FR-001 | Cadastrar usuário com nome, e-mail e senha conforme política de senha. | MVP |
| FR-002 | Exigir confirmação de e-mail antes de criar workspace ou iniciar trial. | MVP |
| FR-003 | Login com e-mail/senha, bloqueio temporário após tentativas falhas e rate limiting. | MVP |
| FR-004 | Recuperar senha por link de uso único com expiração. | MVP |
| FR-005 | 2FA via TOTP opcional para clientes e obrigatório para administradores da plataforma. | MVP |
| FR-006 | Alterar e-mail (com reconfirmação) e senha, gerando `AuditLog` e notificação por e-mail. | MVP |
| FR-007 | Listar e encerrar sessões ativas. | V1 |
| FR-008 | Selecionar idioma/formato (pt-BR padrão; estrutura para i18n). | MVP |

## 2. Workspace e família

| ID | Requisito | Release |
|---|---|---|
| FR-010 | Criar workspace escolhendo tipo `Individual` ou `Family`, nome e fuso horário (padrão `America/Sao_Paulo`). | MVP |
| FR-011 | Permitir que um usuário participe de vários workspaces e alterne entre eles. | MVP |
| FR-012 | Convidar membro por e-mail com papel `Admin`, `Member` ou `Viewer`; convite de uso único com expiração. | MVP |
| FR-013 | Aceitar convite com conta existente ou criando conta nova, sem exigir pagamento do convidado. | MVP |
| FR-014 | Revogar convite pendente, alterar papel e remover membro (efeito imediato). | MVP |
| FR-015 | Transferir propriedade do workspace para outro membro `Admin`. | V1 |
| FR-016 | Limitar membros por workspace (proposta: 6; parâmetro configurável). | MVP |
| FR-017 | Registrar `CreatedByUserId` e, opcionalmente, `ResponsibleMemberId` em transações, distinguindo quem digitou de quem é responsável. | MVP (CreatedBy) / V2 (Responsible) |
| FR-018 | Dashboard familiar: renda familiar, despesas por membro responsável, contas compartilhadas, objetivos familiares. | V2 |
| FR-019 | Cadastrar dependentes sem login (pessoas do workspace) para atribuição de gastos. | V2 |

## 3. Assinatura (SaaS)

| ID | Requisito | Release |
|---|---|---|
| FR-030 | Exibir plano, preço (R$ 19,90/mês) e data da primeira cobrança antes do cadastro do meio de pagamento. | MVP |
| FR-031 | Coletar meio de pagamento por tokenização do gateway no navegador; o servidor recebe apenas o token. | MVP |
| FR-032 | Iniciar trial de 30 dias somente após o gateway aceitar o meio de pagamento. | MVP |
| FR-033 | Manter estado da assinatura (`Trialing`, `Active`, `PastDue`, `Suspended`, `Canceled`, `Expired`) apenas a partir do backend e de webhooks. | MVP |
| FR-034 | Processar webhooks de forma idempotente (pagamento aprovado/rejeitado, assinatura criada/cancelada/pausada/retomada, meio de pagamento atualizado). | MVP |
| FR-035 | Dunning: notificar falha, novas tentativas, período de tolerância, acesso limitado (somente leitura) e suspensão, conforme `13-subscription-billing.md`. | MVP |
| FR-036 | Permitir ao Owner atualizar o meio de pagamento, cancelar a assinatura e ver histórico de cobranças. | MVP |
| FR-037 | Ao cancelar, manter acesso até o fim do período pago e oferecer exportação de dados. | MVP |
| FR-038 | Enviar e-mails de ciclo de vida (TrialStarted, TrialEnding 7/3/1 dias, SubscriptionActivated, PaymentApproved, PaymentFailed, SubscriptionSuspended, SubscriptionCanceled). | MVP |
| FR-039 | Suporte a cupons e múltiplos planos. | V2 |

## 4. Onboarding e primeiro acesso

| ID | Requisito | Release |
|---|---|---|
| FR-050 | Wizard de onboarding financeiro (renda, tipo de renda, data de recebimento, dependentes, contas, cartões, compromissos fixos, dívidas, reserva, investimentos, objetivos). | MVP |
| FR-051 | Respostas do onboarding criam entidades reais (contas, recorrências, cartões, dívidas, metas em rascunho). | MVP |
| FR-052 | Permitir pular etapas e retomar o onboarding depois. | MVP |
| FR-053 | Gerar diagnóstico inicial v0 com 4 indicadores, explicação e próximo passo. | MVP |
| FR-054 | Checklist de primeiro acesso com progresso, itens "não se aplica" e atalhos. | MVP |
| FR-055 | Empty states orientados a ação em todas as telas de listagem. | MVP |

## 5. Dashboard

| ID | Requisito | Release |
|---|---|---|
| FR-070 | Exibir saudação, saldo consolidado, receitas, despesas e resultado do mês. | MVP |
| FR-071 | Exibir previsão de fechamento do mês com decomposição do cálculo. | MVP |
| FR-072 | Exibir próximas contas a pagar/receber e contas atrasadas (derivadas). | MVP |
| FR-073 | Exibir faturas abertas, limite usado/disponível dos cartões. | MVP |
| FR-074 | Exibir orçamento do mês por categoria com percentual usado. | MVP |
| FR-075 | Exibir mini projeção de fluxo de caixa e alerta de déficit futuro. | MVP |
| FR-076 | Exibir resumo de dívidas e data estimada livre de dívidas. | MVP |
| FR-077 | Modo recuperação: reordenar e destacar plano de recuperação quando houver déficit ou dívidas caras/atrasadas. | MVP (básico) / V1 (com plano) |
| FR-078 | Exibir saúde financeira, metas, patrimônio, evolução patrimonial e insights. | V1 |
| FR-079 | Permitir ao usuário reorganizar/ocultar cards do dashboard. | V1 |

## 6. Contas financeiras

| ID | Requisito | Release |
|---|---|---|
| FR-090 | CRUD de contas: nome, instituição, tipo (corrente, poupança, carteira, conta digital, investimento, dinheiro, outros), saldo inicial, data do saldo inicial, cor, ícone, status. | MVP |
| FR-091 | Calcular saldo atual = saldo inicial + efeitos de transações pagas; exibir saldo previsto. | MVP |
| FR-092 | Arquivar conta (sem excluir histórico); impedir exclusão com transações. | MVP |
| FR-093 | Ajuste de saldo (conciliação manual) gerando transação de ajuste identificada. | MVP |
| FR-094 | Marcar conta como incluída ou não no saldo consolidado/reserva. | MVP |

## 7. Transações

| ID | Requisito | Release |
|---|---|---|
| FR-110 | Registrar receita, despesa e transferência com descrição, valor, data, competência, categoria, subcategoria, conta ou cartão, tags, observações e status (`Pending`, `Paid`, `Canceled`; `Overdue` derivado). | MVP |
| FR-111 | Transferência entre contas sem afetar receitas/despesas. | MVP |
| FR-112 | Parcelamento com geração de parcelas futuras pelo `InstallmentEngine` e pré-visualização. | MVP |
| FR-113 | Recorrência a partir de uma transação (cria `RecurringTransaction`). | MVP |
| FR-114 | Edição/exclusão de parcelas e recorrências com escopo "somente esta", "esta e as próximas", "todas". | MVP |
| FR-115 | Divisão de transação em múltiplas categorias (split), com soma igual ao total. | V1 |
| FR-116 | Anexos (comprovantes) com limite de tamanho/tipo e armazenamento seguro. | V1 |
| FR-117 | Listagem com paginação, filtros (período, conta, cartão, categoria, tag, membro, status) e busca server-side. | MVP |
| FR-118 | Edição em lote de categoria, tags e status. | V1 |
| FR-119 | Marcar como pago/recebido informando data e conta efetiva. | MVP |

## 8. Categorias e tags

| ID | Requisito | Release |
|---|---|---|
| FR-130 | Categorias padrão criadas com o workspace (Moradia, Alimentação, Transporte, Saúde, Educação, Lazer, Assinaturas, Compras, Filhos, Pets, Impostos, Dívidas, Investimentos, Outros; receitas: Salário, Renda extra, Rendimentos, Outros). | MVP |
| FR-131 | Criar, editar, arquivar categorias e subcategorias (2 níveis). | MVP |
| FR-132 | Classificar categoria como essencial/não essencial (insumo do diagnóstico e do plano). | MVP |
| FR-133 | Mesclar categorias, migrando transações. | V1 |
| FR-134 | CRUD de tags. | MVP |

## 9. Cartões de crédito

| ID | Requisito | Release |
|---|---|---|
| FR-150 | CRUD de cartão: nome, bandeira, limite, dia de fechamento, dia de vencimento, conta de pagamento padrão. | MVP |
| FR-151 | Atribuir automaticamente cada compra à fatura correta pela data de fechamento. | MVP |
| FR-152 | Exibir limite total, utilizado e disponível (considerando parcelas futuras). | MVP |
| FR-153 | Exibir fatura atual, próximas faturas projetadas e faturas fechadas. | MVP |
| FR-154 | Pagamento de fatura (total, mínimo ou parcial) como movimentação da conta, sem dupla contagem de despesa. | MVP |
| FR-155 | Pagamento parcial sugere cadastrar saldo remanescente como dívida de cartão (rotativo). | MVP |
| FR-156 | Estorno/crédito na fatura. | V1 |
| FR-157 | Ajuste manual de valor da fatura para conciliação com o banco. | V1 |

## 10. Orçamento

| ID | Requisito | Release |
|---|---|---|
| FR-170 | Definir orçamento mensal por categoria. | MVP |
| FR-171 | Exibir planejado, realizado (por competência), restante e percentual. | MVP |
| FR-172 | Alertas em 70%, 80%, 90% e 100% (limiares configuráveis). | MVP (in-app) / V1 (e-mail) |
| FR-173 | Orçamento por subcategoria. | V1 |
| FR-174 | Copiar orçamento do mês anterior e sugerir valores pela média de 3/6 meses. | V1 |
| FR-175 | Orçamento total mensal (teto global). | V1 |

## 11. Recorrências

| ID | Requisito | Release |
|---|---|---|
| FR-190 | CRUD de transações recorrentes (receita/despesa) com frequência `Weekly`, `Monthly`, `Quarterly`, `Yearly`, `Custom` (a cada N dias/semanas/meses), data inicial, fim opcional, valor fixo ou estimado. | MVP |
| FR-191 | Prever ocorrências futuras para projeção sem persistir; materializar ocorrências como `Pending` em janela configurável. | MVP |
| FR-192 | Ajustar data em fins de semana/feriados (opcional) e "último dia do mês". | V1 |
| FR-193 | Detectar possíveis recorrências não cadastradas (assinaturas) a partir do histórico. | V1 |

## 12. Dívidas

| ID | Requisito | Release |
|---|---|---|
| FR-210 | CRUD de dívidas: tipo (cartão, empréstimo, financiamento, cheque especial, pessoal, tributária, outros), credor, saldo devedor, taxa de juros e periodicidade, CET quando disponível, nº de parcelas, valor da parcela, vencimento, valor mínimo, possibilidade de antecipação, observações. | MVP |
| FR-211 | Derivar atraso e dias em atraso; permitir override manual explícito. | MVP |
| FR-212 | Registrar pagamentos de dívida, atualizando saldo e vinculando à transação. | MVP |
| FR-213 | Gerar parcelas da dívida no fluxo de caixa. | MVP |
| FR-214 | Marcar dívida como quitada/renegociada, preservando histórico. | MVP |

## 13. Planejamento de dívidas

| ID | Requisito | Release |
|---|---|---|
| FR-230 | Simular Avalanche e Snowball com valor mensal disponível e aporte extra. | MVP |
| FR-231 | Simular Liberação de fluxo e Estratégia personalizada (ordem definida pelo usuário). | V1 |
| FR-232 | Simular aporte pontual em data futura (ex.: bônus de dezembro). | V1 |
| FR-233 | Comparar cenários: prazo, total pago, juros, economia relativa, data livre de dívidas, com premissas explícitas. | MVP |
| FR-234 | Salvar estratégia escolhida como `DebtPlan` ativo e acompanhar progresso e desvios. | V1 |
| FR-235 | Indicar dívidas sem taxa informada e o efeito disso na confiabilidade da simulação. | MVP |

## 14. Plano de recuperação financeira

| ID | Requisito | Release |
|---|---|---|
| FR-250 | Gerar plano em etapas (estabilizar fluxo, eliminar déficit, reserva mínima, dívidas caras, demais dívidas, reserva completa, patrimônio) a partir dos dados do workspace. | V1 |
| FR-251 | Cada etapa com objetivo, ações, prazo estimado, progresso e indicadores. | V1 |
| FR-252 | Explicar premissas e não apresentar resultados como garantia. | V1 |
| FR-253 | Recalcular o plano mensalmente ou sob demanda, registrando versões. | V1 |

## 15. Fluxo de caixa

| ID | Requisito | Release |
|---|---|---|
| FR-270 | Projeção de saldo por dia para 30, 60 e 90 dias. | MVP |
| FR-271 | Projeção mensal para 6 e 12 meses. | V1 |
| FR-272 | Considerar saldo, receitas e despesas recorrentes, transações futuras, parcelas, faturas, parcelas de dívidas e contribuições de metas. | MVP (sem metas) / V1 |
| FR-273 | Detectar `FutureCashDeficit` informando data, valor e evento causador. | MVP |
| FR-274 | Exibir decomposição "Como calculamos?" e lista de eventos projetados. | MVP |
| FR-275 | Filtrar projeção por conta(s). | V1 |

## 16. "Posso comprar?"

| ID | Requisito | Release |
|---|---|---|
| FR-290 | Simular compra (produto, valor, forma: à vista, cartão Nx, data) sem gravar dados. | V1 |
| FR-291 | Mostrar impacto no orçamento, fluxo futuro, comprometimento de renda, metas e plano de dívidas, em cenários comparáveis. | V1 |
| FR-292 | Converter a simulação em transação real com um clique. | V1 |

## 17. Metas, reserva e patrimônio

| ID | Requisito | Release |
|---|---|---|
| FR-310 | CRUD de metas: nome, tipo, valor alvo, valor atual, data alvo, contribuição mensal. | V1 |
| FR-311 | Calcular contribuição mensal necessária e status (no ritmo, atrasada, concluída). | V1 |
| FR-312 | Registrar contribuições vinculadas a contas. | V1 |
| FR-313 | Reserva de emergência: calcular despesas essenciais médias e alvo de 3/6/9/12 meses; mostrar progresso. | V1 |
| FR-314 | Cadastrar ativos (dinheiro, contas, investimentos, imóveis, veículos, outros) e passivos; calcular `NetWorth`. | V1 |
| FR-315 | Snapshot mensal de patrimônio e gráfico de evolução. | V1 |

## 18. Saúde financeira e insights

| ID | Requisito | Release |
|---|---|---|
| FR-330 | Calcular indicadores `SavingsRate`, `DebtToIncome`, `EssentialExpenseRatio`, `EmergencyFundCoverage`, `CreditCardUtilization`, `CashFlowMargin`, `DebtServiceRatio`, `BudgetAdherence`. | MVP (4) / V1 (8) |
| FR-331 | Cada indicador com valor, classificação, explicação, histórico e ações possíveis. | V1 |
| FR-332 | Score consolidado opcional com fórmula transparente e versionada. | V1 |
| FR-333 | Calcular `FinancialStage` com histerese e explicar o enquadramento. | V1 |
| FR-334 | Gerar insights derivados de dados reais (variação por categoria, assinaturas recorrentes, gasto em fins de semana, peso da fatura na renda, déficit futuro). | V1 (básicos) / V2 (avançados) |
| FR-335 | Permitir dispensar insight e dar feedback (útil / não útil). | V1 |

## 19. Importação e categorização

| ID | Requisito | Release |
|---|---|---|
| FR-350 | Importar OFX, CSV e Excel com upload, leitura, preview, mapeamento de colunas, categorização, detecção de duplicados, revisão e confirmação. | V1 (candidato a MVP tardio) |
| FR-351 | Desfazer importação por lote. | V1 |
| FR-352 | Categorização automática por regras, histórico e normalização de estabelecimento. | V1 |
| FR-353 | Correção manual pode gerar regra futura (opcional, com confirmação). | V1 |
| FR-354 | Gerenciar regras de categorização. | V1 |

## 20. Relatórios e exportação

| ID | Requisito | Release |
|---|---|---|
| FR-370 | Relatórios: receitas × despesas, despesas por categoria, fluxo mensal, evolução de gastos. | MVP (básicos) |
| FR-371 | Relatórios: evolução patrimonial, dívidas, cartões, orçamento, metas, saúde financeira, cash flow forecast. | V1 |
| FR-372 | Filtros: período, conta, categoria, membro, tag. | MVP (período/conta/categoria) / V1 |
| FR-373 | Exportar relatórios/transações em CSV. | V1 |
| FR-374 | Exportar Excel e PDF. | V2 |

## 21. Notificações

| ID | Requisito | Release |
|---|---|---|
| FR-390 | Notificações in-app: conta vencendo, fatura fechando, orçamento no limite, saldo futuro negativo, meta atrasada, trial terminando, pagamento recusado. | MVP (subset) / V1 |
| FR-391 | Notificações por e-mail com `NotificationPreference` por tipo e canal. | V1 |
| FR-392 | Push e WhatsApp. | V2+ |

## 22. Open Finance

| ID | Requisito | Release |
|---|---|---|
| FR-410 | Conectar instituição via provedor autorizado do ecossistema Open Finance Brasil, registrando consentimento. | V2 |
| FR-411 | Sincronizar contas, transações, cartões, empréstimos e investimentos de forma assíncrona. | V2 |
| FR-412 | Renovar e revogar consentimento; exibir status e validade. | V2 |
| FR-413 | Nunca armazenar credenciais bancárias; nunca fazer scraping. | V2 |

## 23. Assistente financeiro (IA)

| ID | Requisito | Release |
|---|---|---|
| FR-430 | Interface conversacional que responde perguntas sobre o workspace usando resultados dos engines e consultas determinísticas. | V2 |
| FR-431 | Exibir fontes/dados usados em cada resposta e "como calculamos". | V2 |
| FR-432 | Recurso desligável por feature flag e por consentimento do usuário. | V2 |

## 24. Administração do SaaS

| ID | Requisito | Release |
|---|---|---|
| FR-450 | Painel administrativo separado (área `/admin`) com autenticação 2FA obrigatória e papéis de plataforma. | MVP |
| FR-451 | Consultar usuários, workspaces (metadados), assinaturas, pagamentos e falhas. | MVP |
| FR-452 | Consultar e reprocessar webhooks. | MVP |
| FR-453 | Gerenciar feature flags (globais e por workspace). | MVP |
| FR-454 | Consultar auditoria e métricas de produto/negócio (MRR, churn, conversão). | V1 |
| FR-455 | Gerenciar planos e cupons. | V2 |
| FR-456 | Sem acesso a dados financeiros dos clientes por padrão; acesso excepcional com justificativa, prazo e auditoria. | MVP |

## 25. Privacidade (LGPD)

| ID | Requisito | Release |
|---|---|---|
| FR-470 | `ExportMyData`: exportar dados pessoais e financeiros do usuário/workspace em formato estruturado. | MVP |
| FR-471 | `DeleteMyAccount`: solicitar exclusão com período de carência e tratamento de workspaces dos quais é Owner. | MVP |
| FR-472 | `RevokeConsent`: revogar consentimentos opcionais (marketing, IA, Open Finance). | MVP (marketing) / V2 |
| FR-473 | Registrar aceite de termos e política com versão e data. | MVP |

## 26. Feature flags

| ID | Requisito | Release |
|---|---|---|
| FR-490 | Flags `OpenFinance`, `AI`, `DebtPlannerV2`, `FamilySharing`, `InvestmentModule`, avaliadas no backend, com escopo global e por workspace. | MVP (mecanismo) |
