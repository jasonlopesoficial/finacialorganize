# Política de Segurança

## Reportar uma vulnerabilidade

Se você encontrou uma vulnerabilidade, **não abra uma issue pública**.

- Envie um relato para o canal de segurança do projeto: `security@<dominio-a-definir>` (**endereço a definir antes do lançamento**).
- Inclua: descrição, impacto, passos para reproduzir, versão/ambiente e, se possível, prova de conceito mínima.
- Não acesse, altere ou exclua dados de terceiros. Use apenas contas de teste próprias.
- Não realize testes de negação de serviço, engenharia social ou ataques físicos.

Compromissos (metas, não SLA contratual):

| Etapa | Prazo-alvo |
|---|---|
| Confirmação de recebimento | 3 dias úteis |
| Avaliação inicial e classificação | 10 dias úteis |
| Correção de vulnerabilidade crítica | o mais rápido possível, com comunicação ao relator |

Divulgação coordenada: pedimos que a divulgação pública aguarde a correção ou 90 dias, o que ocorrer primeiro, salvo acordo diferente.

## Versões suportadas

O produto é um SaaS com implantação contínua. Apenas a **versão em produção** recebe correções de segurança. Não há versões instaláveis suportadas pelo cliente.

## Princípios de segurança do projeto

- Dados financeiros pertencem ao **Workspace** e são isolados por tenant em múltiplas camadas.
- Dados de cartão **nunca** passam pelos nossos servidores: tokenização no gateway; armazenamos apenas token, bandeira, últimos 4 dígitos e validade.
- Credenciais bancárias **nunca** são coletadas; integração bancária somente via Open Finance com consentimento.
- Administradores da plataforma não acessam dados financeiros de clientes por padrão (least privilege; acesso excepcional auditado).
- Secrets nunca são versionados; configuração por variáveis de ambiente e secret manager.
- Operações críticas são auditadas.
- Cálculos financeiros são determinísticos e testados; IA não calcula valores.

Detalhes técnicos: [`docs/11-security.md`](docs/11-security.md). Privacidade: [`docs/12-lgpd.md`](docs/12-lgpd.md).

## Para contribuidores

- Nunca commitar secrets, `.env`, dumps de banco ou dados reais de clientes.
- Não registrar em log senhas, tokens, CVV, número de cartão ou dados financeiros detalhados.
- Todo handler que acessa dados financeiros precisa de teste de isolamento de tenant e de autorização.
- Mudanças em autenticação, autorização, billing ou criptografia exigem revisão com foco em segurança.
