# 30 — Análise Competitiva (Benchmark)

> Status: rascunho v1 · Consulta realizada em **2026-10-01** · Responsável: Produto
> Escopo: análise **conceitual** de produtos de Personal Financial Management (PFM). Nenhum código, identidade visual, texto ou propriedade intelectual de terceiros é reproduzido.
> Preços mudam com frequência, variam por região, loja de aplicativos e promoção. Preço confirmado na **página oficial** é marcado como `OFICIAL`; preço obtido só em fontes secundárias é marcado como **NEEDS VALIDATION**.

## 1. Resumo executivo

1. **O mercado brasileiro é de "trackers"**. Mobills, Organizze, Minhas Economias e Meu Dinheiro resolvem bem *registrar e categorizar* (pergunta "para onde meu dinheiro está indo?"). Nenhum dos líderes nacionais analisados se posiciona com um **motor de dívidas, plano de recuperação ou simulação de decisão** como proposta central.
2. **Open Finance virou item de preço, não diferencial**. Organizze cobra um plano específico mais caro para conexão bancária; Mobills inclui integração automática no Premium. Sincronização é *table stakes* a médio prazo, mas com custo variável relevante (provedor/agregador) — ver `19-open-finance.md`.
3. **Os produtos dos EUA mostram o próximo passo**: Monarch (projeção de fluxo de caixa, colaboração do casal, assistente de IA), YNAB (método de orçamento, compartilhamento com até 6 pessoas, calculadora de empréstimos), Copilot (categorização com aprendizado), Rocket Money (assinaturas recorrentes e cancelamento). Nenhum foi feito para a realidade brasileira de **cartão parcelado sem juros, rotativo, cheque especial e endividamento de alto custo**.
4. **Apps de PFM independentes sumiram no Brasil quando adquiridos por bancos/carteiras** (Guiabolso → PicPay, encerrado em nov/2022; Olivia → Nubank, app encerrado em 2022). Bancos absorvem funcionalidades de PFM, mas apenas sobre os próprios produtos — a visão **consolidada e neutra** continua sendo espaço para um player independente.
5. **Nova onda: assistentes de gastos pelo WhatsApp com IA** (ZapGastos, Financinha, FinAI e similares; Mobills PRO também comunica assistente via WhatsApp). Reduzem drasticamente o atrito de registro. Isso é ameaça e oportunidade (canal de captura futuro — ver `21-notifications.md`).
6. **Preço**: R$ 19,90/mês está **acima** do Premium anual da Mobills (≈ R$ 8,33/mês equivalente) e **abaixo** do Organizze mensal (R$ 35 a R$ 69). O valor percebido precisa vir de **decisão e recuperação**, não de registro — caso contrário competimos por preço com produtos mais baratos.

## 2. Perfis dos concorrentes

### 2.1 Mobills (Brasil)
- **Proposta de valor**: controle de gastos e cartões em um só lugar, simples, multiplataforma.
- **Público**: pessoa física brasileira, massa, foco mobile. Empresa reporta mais de 10 milhões de usuários (dado autodeclarado).
- **Preço**: Premium **R$ 99,90/ano** (`OFICIAL`, mobills.com.br/pricing, consulta 2026-10-01). Fontes secundárias citam R$ 119,90/ano e promoções de até 60% — **NEEDS VALIDATION** sobre preço de tabela. Mobills PRO (Premium + assistente com IA no WhatsApp) citado em landing page a R$ 299,90/ano — **NEEDS VALIDATION**. Trial de 7 dias citado em fonte secundária.
- **Funcionalidades-chave**: múltiplos cartões, planejamento mensal/orçamento, relatórios, integração automática de contas e cartões, objetivos, lembretes de contas, iOS/Android/web.
- **Fortes**: marca conhecida, preço baixo, controle de cartões, ampla base.
- **Fracos percebidos**: foco em registro e relatórios do passado; planejamento de dívidas e projeção não são centrais; modelo freemium com upsell.

### 2.2 Organizze (Brasil)
- **Proposta de valor**: organização financeira simples, interface limpa.
- **Público**: pessoa física; plano superior inclui contas PJ.
- **Preço** (`OFICIAL`, organizze.com.br/planos, consulta 2026-10-01):
  - Manual: R$ 35/mês ou R$ 199,90/ano (12x R$ 19,90);
  - Conectado: R$ 45/mês ou R$ 399,90/ano — até 3 contas/cartões conectados, atualização automática diária;
  - Conectado Plus: R$ 69/mês ou R$ 599,90/ano — até 10 conexões, PF e PJ.
  - Trial de 7 dias.
- **Funcionalidades-chave**: contas e cartões, categorias e subcategorias, limites de gastos, alertas de contas, relatórios, categorização com IA, conexão bancária via Open Finance nos planos "Conectado".
- **Fortes**: UX simples; monetização explícita do Open Finance por camada de preço.
- **Fracos percebidos**: preço alto para quem quer sincronização; poucas ferramentas de futuro (dívidas, simulação, recuperação).

### 2.3 Minhas Economias (Brasil)
- **Proposta de valor**: controle financeiro gratuito com conteúdo de educação financeira.
- **Preço**: gratuito, monetizado por publicidade/parcerias; compras no app ("clube") citadas em fonte secundária — **NEEDS VALIDATION**.
- **Funcionalidades-chave**: receitas/despesas, sincronização em nuvem, gráficos, metas ("Metas e Sonhos"), comparativos de indicadores (CDI, poupança, dólar, Ibovespa).
- **Fortes**: custo zero, longevidade.
- **Fracos percebidos**: experiência com anúncios; profundidade analítica limitada.

### 2.4 Meu Dinheiro (Brasil)
- **Proposta de valor**: gestor financeiro web completo para pessoa, família e pequena empresa.
- **Preço** (`OFICIAL` para estrutura de planos; valores exatos por plano **NEEDS VALIDATION**): Básico gratuito por 12 meses (até 100 lançamentos/mês), Pessoal (250/mês), Plus (500/mês, 1 usuário adicional), **Família (1.000/mês, 3 usuários adicionais)**. Fonte secundária cita R$ 199,90 (anual) para o Pessoal. Sem renovação automática.
- **Funcionalidades-chave**: cartão de crédito, recorrências, anexos, orçamento, **fluxo de caixa e saldos projetados**, centros de custo, conciliação bancária, importação OFX/PDF/XLS, multimoeda, Carnê-Leão.
- **Fortes**: profundidade "contábil", plano família, projeção, importação de extratos.
- **Fracos percebidos**: aparência de ferramenta de gestão/ERP, curva de aprendizado; limitação por volume de lançamentos; orientação (o "o que fazer") pouco presente.

### 2.5 Guiabolso (Brasil — histórico) e Olivia (Brasil — histórico)
- **Guiabolso**: pioneiro de agregação automática no Brasil; adquirido pelo PicPay em 2021; app encerrado em **novembro de 2022**, funções migradas para o app do PicPay.
- **Olivia**: PFM com IA para sugestões de economia; adquirida pelo Nubank (concluído em jan/2022); app encerrado meses depois.
- **Lição**: (a) PFM gratuito sustentado por dados/cross-sell tende a ser absorvido por instituições financeiras; (b) usuários perderam histórico — **portabilidade e exportação de dados** (`ExportMyData`) são argumento de confiança; (c) há demanda órfã por uma visão independente.

### 2.6 Apps de bancos e carteiras digitais (Brasil)
- Bancos digitais e incumbentes oferecem categorização de gastos, visão de fatura, "caixinhas"/objetivos e, em alguns casos, agregação via Open Finance. Detalhes variam por instituição — **NEEDS VALIDATION** por banco.
- **Fortes**: gratuitos, dados nativos e em tempo real, confiança institucional.
- **Fracos percebidos**: visão parcial (centrada na própria instituição), conflito de interesse ao "orientar" sobre crédito que o próprio banco vende, pouca visão familiar e de planejamento de dívidas entre credores.

### 2.7 YNAB — You Need A Budget (EUA)
- **Proposta de valor**: método de orçamento base zero ("dar uma função a cada unidade monetária"), mudança de comportamento.
- **Preço** (`OFICIAL`, ynab.com/pricing, consulta 2026-10-01): US$ 14,99/mês ou US$ 109/ano; **trial de 34 dias sem cartão de crédito**; assinatura compartilhável com até 6 pessoas sem custo adicional. Fontes secundárias apontam preço maior via loja da Apple — **NEEDS VALIDATION**.
- **Funcionalidades-chave**: orçamento por envelopes, metas/targets, calculadora de empréstimos (simulação de pagamento extra), importação/sincronização, compartilhamento familiar.
- **Fortes**: metodologia clara e comunidade/educação forte; ensina comportamento.
- **Fracos percebidos**: curva de aprendizado; método rígido; não pensado para parcelamento brasileiro.
- **Lição para nós**: método explícito + educação gera retenção; trial **sem cartão** é norma neste segmento (risco para nossa exigência — ver RSK-005).

### 2.8 Monarch Money (EUA)
- **Proposta de valor**: visão completa do patrimônio e planejamento, com colaboração de casal/família.
- **Preço**: Core US$ 14,99/mês ou US$ 99,99/ano; Plus ≈ US$ 199/ano (planejamento avançado/aposentadoria); trial de 7 dias (página oficial confirma trial de uma semana e existência de Core/Plus; valores via fontes secundárias — **NEEDS VALIDATION**).
- **Funcionalidades-chave**: agregação de contas, orçamento flexível por categoria/grupo, **fluxo de caixa e previsão**, relatórios, colaboração familiar (atribuição de transações por pessoa), planejamento, assistente de IA, sem anúncios.
- **Fortes**: melhor referência de **finanças a dois/família** e de visão "futuro + patrimônio".
- **Fracos percebidos**: preço alto; dependência de agregadores dos EUA.

### 2.9 Copilot Money (EUA)
- **Proposta de valor**: PFM premium com UX refinada e categorização inteligente.
- **Preço**: US$ 13/mês ou US$ 95/ano, trial de 1 mês, plano único (fontes secundárias — **NEEDS VALIDATION**). Ecossistema Apple; acesso web adicionado em dez/2025 (fonte secundária).
- **Funcionalidades-chave**: categorização com aprendizado pelas correções do usuário, detecção de recorrências, orçamento mensal, investimentos e patrimônio.
- **Fortes**: excelência de UX, "o app aprende com você".
- **Fracos percebidos**: sem Android; nicho premium.
- **Lição**: correções do usuário viram regras — exatamente o conceito do nosso `TransactionCategorizationEngine`.

### 2.10 Rocket Money (EUA)
- **Proposta de valor**: encontrar e cancelar assinaturas, reduzir contas.
- **Preço**: Premium "pague quanto quiser" (≈ US$ 7 a 14/mês), Premium+ ≈ US$ 15/mês; negociação de contas cobrada por taxa de sucesso (fontes secundárias — **NEEDS VALIDATION**).
- **Funcionalidades-chave**: detecção de assinaturas, concierge de cancelamento, alertas de saldo, patrimônio, metas com poupança automática, relatório de crédito.
- **Fortes**: valor tangível e imediato ("economizei R$ X").
- **Fracos percebidos**: concierge e negociação dependem do mercado dos EUA.
- **Lição**: **mostrar economia concreta** cedo (insight de assinaturas recorrentes) é poderoso para conversão do trial.

### 2.11 Wallet by BudgetBakers (Europa/global)
- **Proposta de valor**: PFM global com ampla cobertura de bancos.
- **Preço**: Premium a partir de ≈ €4,49/mês, planos plurianuais e vitalícios ocasionais (fontes secundárias — **NEEDS VALIDATION**). Disponibilidade de sincronização com bancos brasileiros não confirmada — **NEEDS VALIDATION**.
- **Funcionalidades-chave**: sincronização bancária (premium), orçamentos, metas, compartilhamento de contas, relatórios.
- **Fortes**: abrangência e multimoeda.
- **Fracos percebidos**: genérico, pouca adaptação ao Brasil.

### 2.12 Assistentes de gastos via WhatsApp com IA (Brasil, emergente)
- Exemplos: ZapGastos, Financinha, FinAI e outros. Registro por texto/áudio/foto ("almoço 32"), categorização automática, painel web simples.
- **Fortes**: atrito de captura próximo de zero; canal que o brasileiro já usa.
- **Fracos percebidos**: análise rasa; risco de a IA "inventar" números; privacidade de dados financeiros trafegando por terceiros.
- **Lição**: captura conversacional é o futuro do registro manual; nossa diferença precisa estar no **o que fazer com os dados**, com cálculos determinísticos.

## 3. Matriz comparativa de funcionalidades

Legenda: ● forte/central · ◐ presente/parcial · ○ ausente ou não identificado · ? não verificado (**NEEDS VALIDATION**)

| Funcionalidade | Mobills | Organizze | Minhas Econ. | Meu Dinheiro | YNAB | Monarch | Copilot | Rocket | Wallet | **Nós (alvo)** |
|---|---|---|---|---|---|---|---|---|---|---|
| Lançamento manual | ● | ● | ● | ● | ● | ◐ | ◐ | ◐ | ● | ● |
| Open Finance / sincronização (BR) | ◐ | ◐ (planos pagos) | ? | ○ | ○ | ○ | ○ | ○ | ? | V2 |
| Importação OFX/CSV | ? | ? | ? | ● | ◐ | ◐ | ? | ? | ◐ | ● (MVP tardio / V1) |
| Cartão de crédito / faturas | ● | ● | ◐ | ● | ◐ | ◐ | ◐ | ◐ | ◐ | ● |
| Parcelamento projetado | ◐ | ◐ | ? | ◐ | ○ | ○ | ○ | ○ | ? | ● |
| Orçamento por categoria | ● | ● | ◐ | ● | ● | ● | ● | ● | ● | ● |
| Recorrências / assinaturas | ◐ | ◐ | ? | ● | ◐ | ● | ● | ● | ◐ | ● |
| Cadastro de dívidas | ○ | ○ | ○ | ◐ | ◐ | ◐ | ○ | ○ | ○ | ● |
| Estratégias de quitação (Avalanche/Snowball) | ○ | ○ | ○ | ○ | ◐ (calculadora) | ? | ○ | ○ | ○ | ● |
| Plano de recuperação financeira | ○ | ○ | ○ | ○ | ◐ (método) | ○ | ○ | ○ | ○ | ● |
| Fluxo de caixa projetado | ○ | ○ | ○ | ● | ◐ | ● | ◐ | ○ | ◐ | ● |
| Alerta de saldo negativo futuro com causa | ○ | ○ | ○ | ◐ | ○ | ◐ | ○ | ◐ | ○ | ● |
| Simulador "Posso comprar?" | ○ | ○ | ○ | ○ | ○ | ? | ○ | ○ | ○ | ● |
| Metas | ● | ◐ | ● | ◐ | ● | ● | ◐ | ● | ● | ● |
| Reserva de emergência calculada | ○ | ○ | ○ | ○ | ◐ | ◐ | ○ | ○ | ○ | ● |
| Patrimônio líquido | ◐ | ○ | ◐ | ◐ | ◐ | ● | ● | ● | ● | ● |
| Indicadores de saúde explicáveis | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ○ | ● |
| Família / multiusuário | ? | ○ | ○ | ● | ● | ● | ? | ○ | ◐ | ● |
| IA (categorização) | ? | ● | ○ | ○ | ○ | ◐ | ● | ◐ | ? | V1 (regras) → V2 (ML) |
| Assistente conversacional | ◐ (PRO, WhatsApp) | ○ | ○ | ○ | ○ | ● | ? | ○ | ○ | V2 |
| Explicabilidade dos cálculos | ○ | ○ | ○ | ○ | ◐ | ○ | ○ | ○ | ○ | ● |
| Mercado/idioma BR | ● | ● | ● | ● | ○ | ○ | ○ | ○ | ◐ | ● |

> A matriz reflete o que foi identificado em fontes públicas na data de consulta. "○" significa "não identificado", não necessariamente inexistente. Recomenda-se validação hands-on (trial) dos 4 concorrentes brasileiros antes do lançamento.

## 4. Lacunas de mercado e oportunidades

### 4.1 Oportunidades priorizadas

| # | Oportunidade | Por que é lacuna | Como atendemos | Fase |
|---|---|---|---|---|
| O1 | **Recuperação de quem está endividado** | Nenhum líder BR trata dívidas entre credores, com simulação de estratégias e plano por etapas. Endividamento das famílias é tema massivo no Brasil. | `DebtEngine` (Avalanche/Snowball/liberação de fluxo/personalizada), plano de recuperação em etapas, dashboard adaptado a endividados. | MVP (núcleo) → V1 |
| O2 | **Previsão com causa ("seu saldo ficará negativo em 18/12 por causa da fatura X")** | Concorrentes BR mostram o passado; projeção existe em poucos e sem explicação do evento causador. | `CashFlowEngine` com trilha de explicação, parcelamentos e faturas futuras. | MVP (básico) → V1 |
| O3 | **Decisão antes da compra ("Posso comprar?")** | Ausente em todos os analisados. Parcelamento brasileiro torna o impacto futuro invisível ao consumidor. | Simulador sobre o fluxo projetado, orçamento, metas e plano de dívidas — cenários, não "sim/não". | V1 |
| O4 | **Família de verdade** | Organizze/Mobills sem foco família; Meu Dinheiro tem multiusuário com cara de ERP; Monarch é referência, mas não no Brasil. | Workspace Familiar com papéis, `CreatedByUserId`, metas familiares e responsáveis. | MVP (convites) → V2 |
| O5 | **Confiança e explicabilidade** | Apps "mágicos" (IA) não mostram o cálculo; usuários perderam dados com Guiabolso/Olivia. | "Como chegamos nesse resultado?" em toda projeção; exportação de dados; IA só explica, nunca calcula. | MVP |
| O6 | **Economia tangível cedo no trial** | Rocket Money prova o valor de mostrar "R$ X economizáveis". | Insights de assinaturas recorrentes e gastos acima da média nas primeiras semanas. | V1 |
| O7 | **Captura de baixo atrito** | WhatsApp/IA reduz digitação; Open Finance custa caro. | Importação OFX/CSV cedo; atalhos de lançamento; canal conversacional em V2. | MVP tardio → V2 |

### 4.2 Diferenciação recomendada (posicionamento)

> "Não é mais um app para anotar gastos. É o GPS que mostra onde você está, o que vai acontecer e o caminho para sair das dívidas e construir reserva."

Mensagens-chave: **clareza** (o que preciso saber), **causa** (por que aconteceu), **caminho** (o que posso fazer), **progresso** (estou avançando).

### 4.3 O que **não** fazer
- Competir em "mais categorias/relatórios" contra Mobills/Organizze.
- Prometer resultado ("saia das dívidas em X meses") — linguagem de simulação e premissas (ver `ANALYSIS.md` C12).
- Depender de IA generativa para números.
- Bloquear exportação de dados.

## 5. Posicionamento de preço (R$ 19,90/mês)

| Referência | Equivalente mensal aproximado | Observação |
|---|---|---|
| Mobills Premium (anual) | ≈ R$ 8,33 | `OFICIAL` R$ 99,90/ano |
| Organizze Manual (anual / mensal) | ≈ R$ 16,66 / R$ 35 | `OFICIAL` |
| Organizze Conectado (anual / mensal) | ≈ R$ 33,33 / R$ 45 | `OFICIAL` |
| Meu Dinheiro Pessoal (anual) | ≈ R$ 16,66 | **NEEDS VALIDATION** |
| YNAB / Monarch / Copilot (mensal) | US$ 13 a 15 | Mercado dos EUA |
| **Nós** | **R$ 19,90** | Mensal, trial 30 dias |

Análise:
- Mensalmente somos **mais baratos** que Organizze (R$ 35+) e mais caros que os planos anuais nacionais. O consumidor brasileiro compara com **planos anuais**.
- Recomendações (decisão de negócio, não técnica):
  1. Oferecer **plano anual** com desconto (ex.: 10 a 12 meses pelo preço de 12) após validar a conversão mensal — modelo já previsto em `13-subscription-billing.md` como evolução.
  2. **Plano Familiar no mesmo preço** (D10) como argumento forte: concorrentes nacionais não oferecem família de forma clara.
  3. Open Finance, quando entrar (V2), provavelmente exige **camada de preço superior** — o custo do agregador é variável por conexão (ver Organizze).
  4. Justificar o preço pela promessa de **recuperação** ("quanto você economiza em juros com o plano") — métrica calculada pelo `DebtEngine`, apresentada como simulação.

## 6. Riscos competitivos

| Risco | Descrição | Mitigação |
|---|---|---|
| Copiabilidade | Concorrentes podem lançar simulador de dívidas rapidamente. | Profundidade (motor, plano em etapas, explicabilidade, família) e velocidade de iteração; dados históricos do usuário criam retenção. |
| Bancos gratuitos | PFM dentro do app do banco, grátis. | Neutralidade multi-instituição; visão familiar; orientação sem conflito de interesse. |
| Assistentes WhatsApp baratos | Captura de baixo atrito com IA. | Importação cedo, canal conversacional futuro, superioridade analítica e confiança nos números. |
| Trial com cartão | YNAB, por exemplo, não exige cartão no trial. | Medir funil; manter `IPaymentGateway` capaz de trial sem cartão como experimento (feature flag). Ver RSK-005. |
| Preço de referência anual baixo | Mobills ≈ R$ 8/mês no anual. | Plano anual e posicionamento de valor (recuperação), não de preço. |
| Open Finance como commodity | Concorrentes já conectam. | Planejar V2 com custo controlado; importação OFX como ponte. |

## 7. Próximos passos de pesquisa
- Trial hands-on de Mobills, Organizze e Meu Dinheiro para validar itens "?" da matriz (**NEEDS VALIDATION**).
- Entrevistas com 10 a 15 pessoas endividadas (persona principal em `02-personas.md`).
- Validar preços oficiais de Monarch, Copilot, Rocket Money e Wallet diretamente nas páginas oficiais.
- Pesquisar custos de agregadores Open Finance brasileiros para precificação da V2.

## 8. Fontes (consultadas em 2026-10-01)

Oficiais:
- Mobills — Preços: https://www.mobills.com.br/pricing/
- Mobills PRO (landing): https://lp2.mobills.com.br/mobills-pro
- Organizze — Planos e Preços: https://www.organizze.com.br/planos/
- Meu Dinheiro — Planos pessoais: https://www.meudinheiroweb.com.br/pessoal/planos/
- Minhas Economias: https://minhaseconomias.com.br/
- YNAB — Pricing: https://www.ynab.com/pricing
- Monarch — Pricing: https://www.monarch.com/pricing
- BudgetBakers — suporte (conexão bancária): https://support.budgetbakers.com/hc/en-us/articles/7076796545554-Connect-disconnect-or-reconnect-your-bank
- PicPay — encerramento do Guiabolso: https://blog.picpay.com/picpay-desliga-guiabolso/

Secundárias (preços e funcionalidades marcados como NEEDS VALIDATION):
- Encaixei — comparativo de preços 2026: https://www.encaixei.com.br/comparativo-de-precos-apps-financas
- ZapGastos — análise Mobills: https://zapgastos.com/compare/mobills/
- Exame — PicPay encerra Guiabolso: https://exame.com/invest/minhas-financas/picpay-encerra-aplicativo-do-guiabolso-apos-integracao/
- Finsiders — Olivia encerra app: https://finsidersbrasil.com.br/noticias-sobre-fintechs/olivia-comprada-pelo-nubank-vai-encerrar-app-no-mes-que-vem/
- Startupi — Nubank conclui compra da Olivia: https://startupi.com.br/nubank-conclui-compra-da-olivia-startup-de-inteligencia-artificial/
- iDinheiro — Minhas Economias: https://www.idinheiro.com.br/financaspessoais/minhas-economias/
- Costbench — YNAB: https://costbench.com/software/personal-finance/ynab/
- Costbench — Monarch: https://costbench.com/software/personal-finance/monarch-money/
- The Penny Hoarder — Monarch: https://www.thepennyhoarder.com/budgeting/monarch-money-review/
- Getfinny — Copilot 2026: https://getfinny.app/blog/copilot-money-pricing-2026
- The Penny Hoarder — Copilot: https://www.thepennyhoarder.com/budgeting/budgeting-copilot-money-review/
- Getfinny — Rocket Money 2026: https://getfinny.app/blog/rocket-money-pricing-2026
- Greenlight — Rocket Money review: https://greenlight.com/learning-center/reviews/rocket-money-review
- Getfinny — Wallet BudgetBakers 2026: https://getfinny.app/blog/wallet-budgetbakers-review-2026
- ZapGastos — assistente financeiro IA: https://zapgastos.com/blog/assistente-financeiro-ia/
- Financinha: https://www.financinha.com.br/
- TechTudo — apps de controle financeiro 2026: https://www.techtudo.com.br/listas/2026/01/10-apps-de-controle-financeiro-para-cuidar-melhor-do-dinheiro-em-2026-edapps.ghtml
