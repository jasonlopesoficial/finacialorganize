# Revisão do marco MVP-α (T-098)

> Data: 2026-10-02 · Fases cobertas: 0, F1 a F10 · Suíte: 415 testes verdes (unitários, arquitetura e integração com PostgreSQL real).
> Este documento registra a revisão da Definition of Done (`CLAUDE.md` §11), as lacunas conhecidas e o roteiro de teste exploratório para os primeiros testadores.

## 1. O que o MVP-α entrega

| Área | Funcionalidades | Fases |
|---|---|---|
| Conta e segurança | Cadastro com e-mail confirmado, login com bloqueio, recuperação de senha, 2FA (TOTP), aceite de termos | F1 |
| Espaços (workspaces) | Individual e familiar, convites por e-mail, papéis (Owner, Admin, Member, Viewer), isolamento por espaço | F2 |
| Assinatura | Trial de 30 dias com cartão tokenizado (gateway simulado), webhooks idempotentes, dunning, e-mails de cobrança | F3 |
| Contas | Saldos atual e previsto calculados dos lançamentos, consolidado disponível, ajuste de saldo, arquivamento | F4, F6 |
| Categorias | Catálogo padrão em 2 níveis com classe de despesa, arquivar movendo lançamentos | F5, F6 |
| Lançamentos | Receita, despesa, transferência, pagar/estornar/cancelar, etiquetas, competência, busca e filtros | F6 |
| Cartões | Faturas pelo ciclo do emissor, compras parceladas (InstallmentEngine), pagamento de fatura sem dupla contagem, limite | F7 |
| Recorrências | Contas fixas e receitas recorrentes, materialização automática, editar "somente esta"/"esta e as seguintes" | F8 |
| Orçamento | Planejado × realizado por competência, alertas 70/80/90/100%, sugestão pela mediana | F9 |
| Notificações | Central in-app com contador de não lidas | F9 |
| Painel | Saldo, mês, próximas contas, cartões, orçamento e checklist de primeiro acesso | F10 |

## 2. Definition of Done — situação por critério

| Critério (`CLAUDE.md` §11) | Situação |
|---|---|
| Domain, Application, Infrastructure, UI por módulo | Atendido em todos os módulos acima |
| Validação server-side | Atendido (FluentValidation + invariantes de domínio) |
| Autorização | Atendido: permissão por papel e por estado da assinatura, verificadas no servidor a cada operação |
| Testes unitários, integração e isolamento | Atendido para handlers e engines. **Lacuna:** testes de componente (bUnit) das páginas com Syncfusion e smoke de ponta a ponta automatizado (Playwright) não foram feitos; a UI foi validada manualmente no contêiner a cada fase |
| Logging e auditoria | Atendido para operações críticas (`AuditLog`) |
| Documentação e `IMPLEMENTATION-PLAN.md` | Atendido; decisões e desvios registrados nas notas de cada tarefa |
| Migrations | Atendido; uma por mudança coesa |

## 3. Lacunas e riscos conhecidos

| Item | Impacto | Tratamento |
|---|---|---|
| Gateway de pagamento real (D1) | Cobrança real ainda não existe; só o gateway simulado | T-057/T-058 bloqueadas até a decisão Mercado Pago × Stripe |
| Sem bUnit/Playwright automatizados para as telas | Regressões visuais só aparecem em teste manual | Planejar na F15 (hardening) |
| Textos do Syncfusion em inglês (ex.: botão "Close" dos diálogos) | Acessibilidade e consistência de idioma | Carregar a localização pt-BR do Syncfusion |
| Fuso fixo America/Sao_Paulo na exibição | Correto para o público-alvo; workspaces com outro fuso exibiriam horário de Brasília | Usar o fuso do workspace quando houver configuração |
| Lista de lançamentos com tabela própria (não `SfGrid`) | Desvio do plano, sem perda funcional | Registrado na T-074 |
| Estorno e antecipação de parcelas (FIN-043) | Cancelar compra já faturada exclui a compra inteira | Próxima evolução de cartões |
| Diagnóstico e perfil financeiro | Ainda não existem (fluxo de caixa na F11, dívidas e estratégias de quitação na F12) | Fase F13 |
| Licença do Syncfusion ausente no ambiente local | O gráfico do fluxo de caixa fica oculto sem `SYNCFUSION_LICENSE_KEY` | Configurar a chave (licença Community ou paga) |
| E-mail para alertas de orçamento e preferências de notificação | Só in-app | FIN-080 (V1) |
| Itens jurídicos (termos, privacidade, LGPD) | Textos marcados NEEDS LEGAL VALIDATION | Revisão jurídica antes de abrir a testadores externos |

## 4. Roteiro de teste exploratório (para testadores)

Ambiente: `http://localhost:8080` (contêiner `financialapp-app`), e-mails em `http://localhost:8025` (Mailpit). Cartões de teste: Visa final 4242 (aprova), Mastercard final 4444 (aprova), Visa final 0002 (recusa a 1ª cobrança).

1. **Cadastro e assinatura:** crie a conta, confirme o e-mail, crie um espaço familiar e inicie o trial com o cartão de teste.
2. **Contas:** cadastre conta corrente e carteira com o saldo de hoje; confira o saldo disponível no painel.
3. **Lançamentos:** registre salário (receita), mercado (despesa paga) e uma conta de luz pendente vencida; confira "A pagar", o atraso e o botão "Pagar".
4. **Transferência:** mova dinheiro entre as contas; confirme que não muda receitas nem despesas.
5. **Cartão:** cadastre um cartão (fechamento e vencimento reais), lance uma compra à vista e outra parcelada; confira as faturas futuras e o limite; pague a fatura atual.
6. **Recorrências:** cadastre aluguel mensal; altere o valor "desta em diante" a partir de um mês futuro.
7. **Orçamento:** crie o orçamento do mês e lance despesas até passar de 80% numa categoria; confira a notificação no sino.
8. **Família:** convide outra pessoa como Member; confira que ela lança e altera só os próprios lançamentos e não vê os dados de cobrança.
9. **Isolamento:** com uma pessoa em dois espaços, confirme que nada de um aparece no outro.

Registre para cada achado: passo, resultado esperado, resultado obtido, captura de tela.

## 5. Para fechar o marco

- [x] Revisão da Definition of Done (este documento)
- [x] Teste exploratório interno no contêiner (validação a cada fase)
- [ ] Revisão jurídica mínima de termos e privacidade antes de testadores externos (NEEDS LEGAL VALIDATION)
- [ ] Convite aos testadores (decisão do responsável pelo produto)
