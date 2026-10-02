# Análise Inicial do Produto — Lacunas, Contradições, Riscos e Decisões

> Status: 2026-10-01 · Etapa 1 do Prompt Mestre. Documento vivo: cada decisão resolvida migra para um ADR ou para `06-business-rules.md` e é marcada aqui como **RESOLVIDA**.

## 1. Compreensão resumida

SaaS brasileiro de finanças pessoais e familiares cujo valor central é **decisão**, não registro: diagnosticar, projetar, planejar (dívidas, reserva, metas) e acompanhar. Tenant lógico = `Workspace` (Individual ou Familiar). Monetização por assinatura única de R$ 19,90/mês com trial de 30 dias condicionado a meio de pagamento tokenizado. Cálculos determinísticos em engines puros; IA apenas explica. Sem Open Finance no início: entrada manual + importação de arquivos.

## 2. Contradições e inconsistências encontradas

| # | Ponto | Problema | Proposta |
|---|---|---|---|
| C1 | "Finanças Familiares" escolhido no cadastro (MVP) × "Family collaboration" só na V2 | Usuário escolhe Familiar e não consegue convidar ninguém | MVP inclui workspace Familiar com **convite por e-mail e papéis básicos** (Owner/Admin/Member/Viewer). V2 traz recursos avançados (responsáveis, visão por membro, contas compartilhadas com rateio). |
| C2 | Motor de dívidas é "um dos principais diferenciais", mas o Debt Planner está na V1 | O MVP não entrega o diferencial | MVP inclui cadastro de dívidas + **comparação Avalanche × Snowball com aporte extra** (núcleo do DebtEngine). Estratégia personalizada, bônus pontual e plano de recuperação completo ficam na V1. |
| C3 | Diagnóstico inicial no onboarding (MVP) × Financial Health na V1 | Diagnóstico depende de indicadores | MVP entrega **diagnóstico v0**: 4 indicadores (margem de fluxo, comprometimento com dívidas, uso de cartão, cobertura de reserva) sem score consolidado. |
| C4 | Importação CSV/OFX na V1, sem Open Finance até V2 | Digitação manual é a maior causa de abandono em PFM | Antecipar **importação OFX/CSV** para o fim do MVP ou início da V1 (prioridade alta). |
| C5 | `Status: Overdue` como estado persistido | Exige job diário e gera inconsistência | `Overdue` é **derivado** (Pending + vencimento passado). |
| C6 | `Debt` com "Atrasada?" e "Dias em atraso" como campos | Dados derivados podem divergir | Derivar de vencimento/pagamentos; permitir apenas override manual explícito. |
| C7 | Exemplo de API `/api/v1/accounts` × Workspace como tenant | Tenant implícito dificulta autorização e cache | Adotar `/api/v1/workspaces/{workspaceId}/accounts`. |
| C8 | Cartão de crédito em "Contas", em "Dívidas" e em "Patrimônio" | Risco de dupla contagem (compra + pagamento de fatura; fatura + dívida) | Compra = despesa por competência; pagamento de fatura = movimentação; fatura em aberto entra como passivo de curto prazo; dívida de cartão só existe quando há saldo **rotativo/parcelado de fatura** (renegociação). |
| C9 | Assinatura por usuário × dados por workspace × usuário em vários workspaces | Quem paga? Membro convidado paga? | Proposta: assinatura pertence ao **Workspace** (pagador = Owner). Membros convidados não pagam. Ver decisão D2. |
| C10 | Trial "com meio de pagamento válido" | Validação de cartão no trial depende de recurso do gateway (pré-autorização/validação zero) | **NEEDS VALIDATION** no gateway escolhido; definir fallback. |
| C11 | Score de saúde financeira × "não criar número arbitrário" | Score consolidado é por natureza uma ponderação | Indicadores individuais primeiro; score só com fórmula publicada e versionada (V1). |
| C12 | Recomendações de dívidas/investimentos × regulação | Pode configurar recomendação de investimento (CVM) | Linguagem de **simulação e educação**; sem recomendar produto financeiro específico; aviso de premissas. **NEEDS LEGAL VALIDATION**. |

## 3. Lacunas (requisitos ausentes)

- Nome comercial, domínio e identidade visual.
- Plano Familiar: mesmo preço? limite de membros? (proposta MVP: até 6 membros, mesmo preço).
- Política de reembolso, cancelamento e acesso após cancelamento (até o fim do período pago).
- Regras de anti-abuso do trial (um trial por pessoa/cartão; uso de CPF?).
- Coleta de CPF: exigida por alguns gateways/emissão fiscal. **NEEDS VALIDATION**.
- Emissão de nota fiscal de serviço (NFS-e) sobre a assinatura — obrigação fiscal do negócio, fora do escopo do produto, mas requer integração ou processo. **NEEDS VALIDATION (contábil)**.
- Destino dos dados quando o Owner sai/cancela um workspace familiar com outros membros (transferência de propriedade).
- Dependentes menores de idade como membros: LGPD exige consentimento parental específico (art. 14). Proposta: dependente é **pessoa cadastrada sem login** até ser maior; login apenas para maiores de 18. **NEEDS LEGAL VALIDATION**.
- Moeda única por workspace no MVP (BRL); multi-moeda fora do escopo.
- Investimentos: apenas saldo/valor manual no MVP (sem cotação).
- Conciliação/saldo informado × saldo calculado (ajuste de saldo).
- Fechamento de mês / bloqueio de períodos: não previsto (proposta: fora do escopo).
- Hospedagem/cloud alvo e orçamento de infraestrutura.
- SLA/suporte ao cliente e canal de atendimento.

## 4. Decisões necessárias (bloqueantes marcadas com ★)

| ID | Decisão | Opções | Recomendação |
|---|---|---|---|
| D1 ★ | Gateway de pagamento inicial | Mercado Pago · Stripe · Pagar.me/Asaas | Mercado Pago (aderência BR, Pix futuro), atrás de `IPaymentGateway`. Validar suporte a trial com cartão via assinatura do próprio gateway. |
| D2 ★ | Unidade de cobrança | Por Workspace · Por usuário (cobre N workspaces) | **RESOLVIDA (2026-10-02, usuário):** assinatura por **Workspace**; pagador = Owner; membros convidados não pagam. |
| D3 ★ | Licença Syncfusion | Community License · Comercial | Verificar elegibilidade (faturamento/equipe). Bloqueia uso em produção. |
| D4 | Cobrança gerenciada pelo gateway × cobrança recorrente orquestrada pela aplicação | Gateway (preapproval/subscription) · App (cartão salvo + cobranças) | Gateway gerencia recorrência; app reage a webhooks (menor escopo PCI e menos código). |
| D5 | Jobs | Hangfire · Quartz.NET · HostedService simples | Hangfire + PostgreSQL (dashboard, retries). Validar compatibilidade com .NET 10. |
| D6 | Render mode Blazor | Interactive Server · WebAssembly · Auto | Interactive Server (dados no servidor, Syncfusion completo, sem duplicar API). |
| D7 | Cloud | Azure · AWS · VPS + Docker | Container-first; decisão adiada para a Fase de deploy. Dados em região Brasil preferencialmente. |
| D8 | Provedor de e-mail | SES · SendGrid · Postmark · Resend | Abstração `IEmailSender`; escolher por custo/entregabilidade. |
| D9 | Error tracking | Sentry · Application Insights · Seq | Depende de D7. |
| D10 | Plano Familiar | Mesmo preço · preço diferenciado | **RESOLVIDA (2026-10-02, usuário):** mesmo preço (R$ 19,90), limite de **6 membros** ativos incluindo o Owner; convites pendentes contam no limite. |

## 5. Dependências críticas

`Identity → Workspace/Tenant → Subscription (gate de acesso) → Accounts/Categories → Transactions → Credit Cards/Installments → Recurring → Budget → Dashboard → CashFlow → Debts → Debt Planner → Health/Insights → Goals/Reserve → Recovery Plan → Imports → Open Finance → AI`.

A assinatura é necessária para lançar, mas não para desenvolver: implementar `IPaymentGateway` com **FakePaymentGateway** primeiro, permitindo construir os módulos financeiros em paralelo à validação do gateway real.

## 6. Riscos principais

Ver `29-risk-register.md`. Destaques: abandono por esforço de digitação; erro de cálculo minando confiança; vazamento entre tenants; requisito de cartão no trial reduzindo conversão de cadastro; dependência de licença Syncfusion; regulação (CVM/BACEN/LGPD) sobre recomendações e Open Finance.
