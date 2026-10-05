# 11 — Segurança da Aplicação

> Status: proposta inicial (2026-10-01). Escopo: aplicação web (Blazor Interactive Server + Minimal API), banco PostgreSQL, jobs, integrações (pagamento, e-mail, Open Finance, IA) e painel administrativo.
> Decisões vigentes: [`CLAUDE.md`](../CLAUDE.md) §6. Relacionados: [12-lgpd](12-lgpd.md), [13-subscription-billing](13-subscription-billing.md), [22-observability](22-observability.md), [`SECURITY.md`](../SECURITY.md).

## 1. Princípios

1. **Defesa em profundidade**: nenhum controle isolado protege dados financeiros; tenant isolation tem 6 camadas (CLAUDE.md §4).
2. **Least privilege**: usuários, papéis de workspace, administradores da plataforma, conexões de banco e jobs recebem só o mínimo necessário.
3. **Secure by default**: endpoints exigem autenticação por padrão (`FallbackPolicy`); exceções são explícitas e revisadas.
4. **Minimização de dados**: não coletar o que não serve à finalidade (ver [12-lgpd](12-lgpd.md)). Cartão nunca toca o servidor.
5. **Backend como fonte da verdade**: assinatura, permissões e cálculos são decididos no servidor.
6. **Auditabilidade**: operações críticas geram `AuditLog` imutável.

## 2. Ativos e fronteiras de confiança

| Ativo | Classificação | Onde vive |
|---|---|---|
| Credenciais (hash de senha, segredo TOTP, recovery codes) | Crítico | `AspNetUsers`/tabelas Identity |
| Dados financeiros do workspace | Confidencial | PostgreSQL, por `workspace_id` |
| Tokens de gateway / customer id / subscription id | Confidencial | Tabelas de billing |
| Tokens/consentimentos Open Finance (do provedor agregador) | Crítico | Tabelas `bank_connection` (criptografado) |
| Anexos e arquivos de importação | Confidencial | Object storage privado |
| Segredos de integração (API keys, webhook secrets) | Crítico | Secret manager / variáveis de ambiente |
| Data Protection key ring | Crítico | Tabela dedicada (criptografada em repouso) |
| Logs e trilha de auditoria | Interno/Confidencial | Backend de logs + `audit_log` |

Fronteiras: navegador ↔ app (HTTPS + circuito SignalR); app ↔ PostgreSQL; app ↔ gateways externos (HTTPS, chaves); gateways → app (webhooks, entrada não confiável); admin ↔ área `/admin`.

## 3. Modelo de ameaças (STRIDE resumido)

| Categoria | Ameaça principal | Controles |
|---|---|---|
| **S**poofing | Credential stuffing, sequestro de sessão, webhook forjado | Lockout + rate limiting, 2FA, cookies seguros, revalidação de security stamp, verificação de assinatura HMAC de webhook |
| **T**ampering | Alteração de `WorkspaceId`/IDs em requisições, adulteração de valores, CSRF | Tenant context no servidor (nunca do cliente), FKs compostas, antiforgery, validação server-side, concorrência otimista (`xmin`) |
| **R**epudiation | Usuário nega alteração/exclusão de dívida ou transação | `AuditLog` com ator, workspace, IP aproximado, correlation id; `CreatedByUserId`/`UpdatedByUserId` |
| **I**nformation disclosure | Vazamento entre tenants, IDOR, logs com dados sensíveis, admin bisbilhotando | Global query filters + testes de isolamento, policies por recurso, redaction de logs, least privilege admin |
| **D**enial of service | Flood em login/cadastro/webhooks, importação gigante, circuitos Blazor esgotados | Rate limiting por IP/usuário, limites de upload, limites de circuito, jobs assíncronos |
| **E**levation of privilege | Member virando Owner, usuário acessando `/admin`, Viewer escrevendo | Policies por papel, PlatformAdmin em esquema de autorização separado + 2FA obrigatório, testes de autorização por papel |

Ameaças específicas do domínio:
- **Abuso de trial** (múltiplas contas com o mesmo cartão) — ver [13-subscription-billing §10](13-subscription-billing.md).
- **Convites** usados para enumeração de e-mails ou spam — rate limiting + resposta neutra.
- **Prompt injection** via descrição de transação/arquivo importado no futuro assistente de IA — ver [20-ai-architecture](20-ai-architecture.md); a IA nunca executa ações sem confirmação e só recebe dados do workspace atual.

## 4. OWASP Top 10 (2021) → controles concretos

| OWASP | Controle no projeto |
|---|---|
| A01 Broken Access Control | `FallbackPolicy = RequireAuthenticatedUser`; policies `Workspace.Read/Write/Manage/Owner`; `ITenantContext` revalida associação; global query filters; FKs compostas `(workspace_id, id)`; teste de isolamento obrigatório por handler; IDs Guid v7 (não sequenciais, mas **não** tratados como segredo). |
| A02 Cryptographic Failures | HTTPS obrigatório + HSTS; hash de senha do Identity (PBKDF2, padrão do `PasswordHasher`); TLS para PostgreSQL em produção; criptografia em repouso do disco/backup; Data Protection para segredos de coluna (§12). |
| A03 Injection | EF Core com consultas parametrizadas; `FromSqlRaw` proibido (usar `FromSql` interpolado parametrizado) — verificado por teste de arquitetura; Razor faz HTML-encode por padrão; `MarkupString` proibido para conteúdo do usuário. CSV injection na exportação: prefixar células iniciadas por `=`, `+`, `-`, `@` com `'`. |
| A04 Insecure Design | Engines puros e testados; máquina de estados de assinatura explícita; threat modeling por épico com impacto em segurança. |
| A05 Security Misconfiguration | Headers de segurança (§9); páginas de erro sem stack trace em produção; `DetailedErrors` do Blazor só em Development; OpenAPI/Scalar desabilitados ou protegidos em produção; Hangfire dashboard só para PlatformAdmin. |
| A06 Vulnerable Components | `dotnet list package --vulnerable --include-transitive` no CI (falha build em High/Critical); Dependabot/Renovate; imagem base Docker atualizada e escaneada (Trivy ou equivalente — **NEEDS DECISION**). |
| A07 Identification & Auth Failures | Política de senha, lockout, 2FA TOTP, confirmação de e-mail, rate limiting, mensagens neutras de login/recuperação, rotação de security stamp em eventos sensíveis. |
| A08 Software & Data Integrity | Webhooks verificados por assinatura; inbox idempotente; pipeline CI com dependências fixadas (lock file `packages.lock.json`); imagens assinadas (futuro). |
| A09 Logging & Monitoring Failures | Logs estruturados com CorrelationId; `AuditLog`; alertas para picos de falha de login, falhas de webhook, erros 5xx (ver [22-observability](22-observability.md)). |
| A10 SSRF | Nenhuma URL fornecida pelo usuário é buscada pelo servidor no MVP. Integrações usam `HttpClient` nomeados com base address fixa. Se no futuro houver busca de URL (logos de instituição etc.), allowlist de hosts. |

## 5. Autenticação (ASP.NET Core Identity)

Configuração proposta (valores ajustáveis via `IOptions`, documentados aqui):

| Item | Valor proposto | Observação |
|---|---|---|
| Comprimento mínimo de senha | **12 caracteres** (alinhado a FIN-001; implementado na T-031) | Preferir comprimento a complexidade (alinhado a NIST SP 800-63B). Lista de senhas comuns (NCSC via SecLists, recurso embutido) e bloqueio de senha que contenha o e-mail. `RequireNonAlphanumeric = false`, `RequireUppercase = false`, `RequireDigit = false`, `RequiredUniqueChars = 4`. |
| Senhas vazadas | Verificação k-anonymity contra Have I Been Pwned (Pwned Passwords) | **NEEDS DECISION** (dependência externa; opcional na V1). |
| Lockout | 5 tentativas → 15 min (`AllowedForNewUsers = true`) | O padrão do Identity é 5 tentativas/5 min; endurecido aqui. |
| Confirmação de e-mail | `RequireConfirmedAccount = true` | Sem e-mail confirmado não há login. |
| 2FA | TOTP (autenticador) + 10 recovery codes | Opcional para clientes (incentivado); **obrigatório** para `PlatformAdmin`. |
| Recuperação de senha | Token do Identity (`DataProtectorTokenProvider`) com validade de 1 h | Resposta neutra ("se o e-mail existir..."). |
| Alteração de e-mail | Confirmação no novo e-mail + notificação ao antigo | Auditar. |
| Login externo (Google/Apple) | Fora do MVP | Avaliar na V1. |
| Passkeys/WebAuthn | Fora do MVP | ASP.NET Core 10 inclui suporte a passkeys no Identity — **NEEDS VALIDATION** antes de adotar. |

Eventos que **rotacionam o security stamp** (invalidando sessões em outros dispositivos): troca de senha, troca de e-mail, ativação/desativação de 2FA, reset de recovery codes, remoção do usuário de workspace (afeta autorização do workspace), ação de "sair de todos os dispositivos".

`SecurityStampValidatorOptions.ValidationInterval`: 5 minutos (padrão do Identity é 30 min). Em Blazor Server, o circuito também revalida o estado de autenticação via `RevalidatingServerAuthenticationStateProvider` (template oficial do Blazor Web App com Identity).

### Links enviados por e-mail

Links de confirmação, redefinição de senha e convites são montados a partir de `App:PublicBaseUrl` (obrigatória e https fora de Development; a aplicação não sobe sem ela), **nunca** do cabeçalho `Host` da requisição: um Host forjado faria o e-mail legítimo apontar para o domínio do atacante (envenenamento de link de redefinição). Coberto por teste de regressão (`EmailLinkHostTests`). Em produção, configurar também `AllowedHosts`.

## 6. Sessão e cookies

| Atributo | Valor |
|---|---|
| `Secure` | `CookieSecurePolicy.Always` |
| `HttpOnly` | `true` |
| `SameSite` | `Lax` (necessário para retorno de redirect de gateways/Open Finance; `Strict` quebraria fluxos de retorno). Cookie de antiforgery: `Strict`. |
| Nome | Prefixo `__Host-` (exige `Secure`, `Path=/`, sem `Domain`) |
| Expiração | Sliding 14 dias com "lembrar-me"; sessão do navegador sem ele. Admin: 8 h absolutas, sem sliding. |
| Logout | Invalida cookie; "sair de todos os dispositivos" rotaciona security stamp. |

Sessões ativas visíveis ao usuário ("dispositivos conectados") — V1 (exige tabela de sessões; **NEEDS DECISION**).

## 7. Autorização

Dois eixos **independentes**:

1. **Papel no workspace** (`WorkspaceMember.Role`): `Owner`, `Admin`, `Member`, `Viewer`.
2. **Papel na plataforma** (`PlatformAdmin`, `PlatformSupport`, `PlatformFinance`): só para funcionários do SaaS; armazenado separadamente (claim emitida apenas a partir de tabela própria), **não** concede acesso a workspaces.

Matriz inicial (detalhe em [06-business-rules](06-business-rules.md)):

| Ação | Owner | Admin | Member | Viewer |
|---|---|---|---|---|
| Ver dados financeiros | ✓ | ✓ | ✓ | ✓ |
| Criar/editar transações, contas, cartões, orçamentos, dívidas, metas | ✓ | ✓ | ✓ | ✗ |
| Excluir registros financeiros | ✓ | ✓ | Próprios (`CreatedByUserId`) | ✗ |
| Importar arquivos / conectar Open Finance | ✓ | ✓ | ✗ | ✗ |
| Convidar/remover membros, alterar papéis | ✓ | ✓ (exceto Owner/Admin) | ✗ | ✗ |
| Assinatura e meio de pagamento | ✓ | ✗ | ✗ | ✗ |
| Excluir workspace / transferir propriedade | ✓ | ✗ | ✗ | ✗ |

Implementação:
- Policies nomeadas (`WorkspacePolicies.CanRead`, `CanWrite`, `CanManageMembers`, `IsOwner`) com `IAuthorizationHandler` que consulta o papel do usuário **no workspace do contexto atual**.
- Handlers da Application recebem `ICurrentUser` e `ITenantContext` e retornam `Error.Forbidden` (não exception).
- Endpoints `/api/v1/workspaces/{workspaceId}/...`: o `workspaceId` da rota é confrontado com a associação; divergência → 404 (não revelar existência).
- Assinatura em estado restritivo aplica **policy de assinatura** (`SubscriptionAccessPolicy`) — ver [13-subscription-billing §5](13-subscription-billing.md).

### Administração da plataforma (least privilege)

- Área `/admin` com policy `PlatformAdminOnly`, 2FA obrigatório, sessão curta, IP allowlist opcional (**NEEDS DECISION**).
- Admin vê: usuários (dados cadastrais mínimos), workspaces (metadados: tipo, nº de membros, datas), assinaturas, pagamentos, webhooks, feature flags, auditoria, métricas agregadas.
- Admin **não** vê: transações, saldos, dívidas, metas, anexos, categorias personalizadas.
- **Break-glass**: acesso excepcional a dados de um workspace só com (a) justificativa textual, (b) ticket/solicitação do cliente referenciada, (c) janela de tempo limitada (ex.: 60 min), (d) `AuditLog` de nível crítico, (e) notificação ao Owner do workspace (**NEEDS DECISION** sobre notificação em casos de investigação de fraude). Implementação na V1; no MVP não existe caminho técnico para admin ler dados financeiros.
- Impersonação de usuário: **não** suportada.

## 8. CSRF e antiforgery

- Blazor Web App (.NET 8+): `app.UseAntiforgery()` + `AddAntiforgery()`; formulários de Static SSR (páginas de Identity) usam `<AntiforgeryToken />` automaticamente via `EditForm`.
- Componentes Interactive Server não usam requisições HTTP por ação (usam o circuito SignalR, autenticado na conexão) — o risco de CSRF concentra-se nos formulários SSR e na API.
- API `/api/v1` autenticada por cookie (MVP, first-party): exige header antiforgery (`RequestVerificationToken`) em métodos não seguros (POST/PUT/PATCH/DELETE). API para terceiros com token bearer na V2 (sem cookie, sem CSRF).
- Endpoint de webhook: excluído de antiforgery (`DisableAntiforgery()`), protegido por assinatura HMAC + rate limiting.

## 9. Headers de segurança e CSP

Middleware próprio (`SecurityHeadersMiddleware`) — **DECIDIDO** na T-025: sem dependência extra; CSP com nonce por requisição para o import map do Blazor.

```
Strict-Transport-Security: max-age=31536000; includeSubDomains   (preload após estabilizar domínio)
X-Content-Type-Options: nosniff
Referrer-Policy: strict-origin-when-cross-origin
X-Frame-Options: DENY                                  (redundante com frame-ancestors)
Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(self)
Cross-Origin-Opener-Policy: same-origin
Content-Security-Policy:
  default-src 'self';
  script-src 'self' 'nonce-{por requisição}' https://sdk.mercadopago.com;   (nonce: import map do Blazor; domínios do gateway — NEEDS VALIDATION)
  style-src 'self' 'unsafe-inline';                     (Syncfusion injeta estilos inline — NEEDS VALIDATION)
  img-src 'self' data: blob:;
  font-src 'self';
  connect-src 'self' wss://<host> https://api.mercadopago.com;   (NEEDS VALIDATION)
  frame-src https://*.mercadopago.com;                  (se o Brick usar iframes — NEEDS VALIDATION)
  frame-ancestors 'none';
  base-uri 'self';
  form-action 'self';
```

Regras:
- Começar em **`Content-Security-Policy-Report-Only`** em staging, coletar violações, depois aplicar.
- Blazor Server não exige `unsafe-eval` (Blazor WebAssembly exigiria `wasm-unsafe-eval`). Scripts inline devem ser evitados; se necessários, usar nonce.
- Domínios exatos dos SDKs de pagamento devem ser confirmados na documentação oficial do gateway escolhido.

## 10. Rate limiting e proteção contra força bruta

`Microsoft.AspNetCore.RateLimiting` (nativo). Partição por IP (anônimo) ou `UserId` (autenticado). Valores iniciais propostos:

| Política | Escopo | Limite proposto | Algoritmo |
|---|---|---|---|
| `auth-login` | IP | 10/min e 50/h | Sliding window |
| `auth-register` | IP | 5/h | Fixed window |
| `auth-recovery` (reset de senha, reenvio de confirmação) | IP + e-mail | 3/h por e-mail | Fixed window |
| `invitations` | Usuário | 20/dia | Fixed window |
| `webhooks` | IP de origem | 300/min | Token bucket |
| `api-default` | Usuário | 120/min | Token bucket |
| `imports` | Workspace | 10/h | Fixed window |
| `ai-assistant` (futuro) | Usuário | definido por custo | Token bucket |

Complementos: lockout do Identity (por conta), atraso progressivo, CAPTCHA após N falhas (Cloudflare Turnstile/hCaptcha — **NEEDS DECISION**), resposta 429 com `Retry-After`. Atrás de proxy reverso, configurar `ForwardedHeaders` com `KnownProxies`/`KnownNetworks` para não particionar pelo IP do proxy.

Blazor Server: limitar `CircuitOptions.MaxRetainedDisconnectedCircuits`, `DisconnectedCircuitRetentionPeriod` e tamanho máximo de mensagem do hub (`MaximumReceiveMessageSize`) — valores a calibrar em teste de carga.

## 11. Validação de entrada

- Server-side obrigatória via FluentValidation em todo command; validação client-side é só UX.
- Valores monetários: `decimal`, faixa `> 0` e `≤ 999.999.999.999,9999` (cabe em `numeric(19,4)`); máximo 2 casas decimais na entrada do usuário para BRL.
- Datas: faixa plausível (ex.: 1900–2100); competência coerente.
- Strings: limites de tamanho alinhados às colunas; normalização Unicode (NFC) e trim; rejeitar caracteres de controle.
- Enums: validar valores definidos (`IsInEnum`).
- IDs de entidades relacionadas: sempre verificados **dentro do workspace atual** (o filtro global garante; a FK composta reforça).

## 12. Dados sensíveis em repouso — decisão sobre criptografia de colunas

| Dado | Decisão | Justificativa |
|---|---|---|
| Valores e descrições de transações | **Sem** criptografia de coluna | Precisam de busca, agregação e índice; protegidos por criptografia de disco/backup, TLS, controle de acesso. Criptografar inviabilizaria relatórios e engines. |
| Segredo TOTP, recovery codes | Gerenciados pelo Identity (recovery codes armazenados como hash a partir do .NET 8? — **NEEDS VALIDATION**) | Avaliar proteção adicional com Data Protection se armazenados em claro. |
| Tokens de acesso/refresh de provedores Open Finance | **Criptografados** com Data Protection (`IDataProtector` com purpose dedicado) | Alto impacto se vazados; nunca consultados por valor. |
| Webhook secrets, API keys | **Nunca no banco**: secret manager/variáveis de ambiente | — |
| Tokens/ids do gateway de pagamento (customer id, subscription id, payment method id) | Sem criptografia de coluna | Não permitem cobrança fora da conta do gateway; necessários para reconciliação e busca. |
| Notas/anexos | Anexos em volume privado do servidor, servidos só pelo endpoint autorizado; backups cifrados (GPG AES-256) | Disco cifrado do VPS: **NEEDS VALIDATION** (ADR-017) |
| CPF (se coletado) | **Criptografado** + hash (HMAC) para busca/anti-abuso | Identificador forte; minimizar exposição. Coleta depende de [13 §10](13-subscription-billing.md). |

Data Protection: key ring persistido no PostgreSQL (`PersistKeysToDbContext`) e **protegido em repouso** com chave mestra externa (certificado ou KMS — **NEEDS DECISION** conforme cloud, ver ADR de deploy). Sem isso, múltiplas instâncias não compartilham cookies e tokens.

## 13. Uploads (anexos e importações)

| Regra | Anexos | Importação (CSV/OFX/XLSX) |
|---|---|---|
| Tamanho máximo | 10 MB | 5 MB |
| Tipos permitidos | PDF, PNG, JPG, WEBP, HEIC (BR-TXN-013) | `.csv`, `.ofx`, `.xlsx` |
| Validação de tipo | Extensão **e** assinatura de arquivo (magic bytes); nunca confiar em `Content-Type` | Idem; OFX validado pelo parser |
| Nome do arquivo | Descartado; armazenado com nome gerado (Guid); nome original guardado só como metadado sanitizado | Idem |
| Armazenamento | Fora do webroot, em volume Docker próprio do servidor ([ADR-017](adr/ADR-017-attachment-storage-local-volume.md)); chave `{workspace}/{anexo}` gerada pela aplicação | Arquivo temporário apagado após importação (retenção máx. 7 dias) |
| Download | Endpoint autorizado que verifica workspace + `Content-Disposition: attachment` + `X-Content-Type-Options: nosniff` | Não há download |
| Antivírus | Futuro (ClamAV ou serviço do provedor de storage) | Futuro |
| Parsing | — | XLSX: biblioteca sem execução de macros, limite de linhas (ex.: 20.000) e de células; proteção contra zip bomb (limitar tamanho descompactado); XML (OFX 2.x) com `DtdProcessing.Prohibit` (XXE) |

## 14. Secrets management

- Desenvolvimento: `dotnet user-secrets` e `.env` local (ignorado pelo Git); `.env.example` sem valores reais.
- CI/CD: secrets do provedor de pipeline (GitHub Actions secrets/environments).
- Produção: secret manager da cloud (Azure Key Vault / AWS Secrets Manager / equivalente — **NEEDS DECISION**, ver D7 em [ANALYSIS](ANALYSIS.md)) injetado via variáveis de ambiente ou provider de configuração.
- Rotação: webhook secrets e API keys rotacionáveis sem downtime (suportar 2 secrets válidos durante a janela de rotação).
- Varredura: `gitleaks` (ou equivalente) em pre-commit/CI.

## 15. Criptografia em trânsito e em repouso

- TLS 1.2+ (preferir 1.3) no edge; HTTPS redirection + HSTS.
- PostgreSQL: `SSL Mode=VerifyFull` em produção.
- Disco do banco e backups criptografados pelo provedor; backups com retenção definida em [24-deployment](24-deployment.md) e testes de restauração periódicos.
- Hash de senha: `PasswordHasher` do Identity (PBKDF2 com HMAC-SHA512 e iterações definidas pela versão do framework).

## 16. Logging seguro

Nunca logar: senhas, tokens (sessão, reset, convite, gateway, Open Finance), CVV, PAN, segredos, conteúdo de anexos, descrições/valores de transações em massa. Usar destructuring com redaction (atributo `[SensitiveData]`/`Microsoft.Extensions.Compliance.Redaction` — **NEEDS VALIDATION** de adoção). Payload bruto de webhook é armazenado na inbox (necessário para reprocessamento), não nos logs, e expurgado após o período de retenção (ver [12-lgpd](12-lgpd.md)).

## 17. Auditoria

Tabela `audit_log` append-only (sem UPDATE/DELETE para o usuário de aplicação — `REVOKE` no banco). Campos: `id`, `occurred_at`, `actor_user_id`, `actor_type` (User/PlatformAdmin/System/Webhook), `workspace_id` (nullable), `action`, `entity_type`, `entity_id`, `ip_hash`, `user_agent` resumido, `correlation_id`, `changes` (jsonb com campos alterados, **sem** valores sensíveis).

Eventos obrigatórios: login (sucesso/falha/lockout), logout global, troca de senha/e-mail, 2FA on/off, convites (criado/aceito/revogado), membros (adicionado/removido/papel alterado), assinatura (todas as transições), meio de pagamento atualizado, dívidas (criação/alteração/quitação/exclusão), importações, conexões Open Finance, exportação de dados (LGPD), exclusão de conta/workspace, acessos break-glass, alterações de feature flag.

## 18. Dependências e cadeia de suprimentos

- `packages.lock.json` + restore com `--locked-mode` no CI.
- `dotnet list package --vulnerable --include-transitive` no CI; falha em High/Critical.
- Atualizações automáticas (Dependabot ou Renovate) semanais.
- Imagem Docker: base oficial `mcr.microsoft.com/dotnet/aspnet:10.0` (variante a definir), usuário não-root, scan de vulnerabilidades no pipeline.
- SBOM (CycloneDX) gerado no build de release — V1.

## 19. Testes de segurança

- Testes de integração: isolamento de tenant, autorização por papel, acesso anônimo negado, admin sem acesso a dados financeiros.
- Testes de webhook: assinatura inválida → 401, replay (mesmo evento) → processado uma vez.
- Testes de arquitetura: proibição de `FromSqlRaw`, `IgnoreQueryFilters` fora da allowlist, `MarkupString` com dados do usuário (revisão).
- DAST com OWASP ZAP baseline contra staging (V1).
- Pentest externo antes do lançamento público (**recomendado**).

## 20. Resposta a incidentes

1. **Detecção**: alertas (picos de 401/403, falha de login, erros de webhook, acesso break-glass, exportações em massa).
2. **Contenção**: revogar sessões (rotação de security stamp em massa), rotacionar secrets, desativar feature/integração via feature flag, bloquear IPs.
3. **Avaliação**: escopo (workspaces/titulares afetados), tipo de dado, risco ou dano relevante.
4. **Comunicação**: a Resolução CD/ANPD nº 15/2024 (Regulamento de Comunicação de Incidente de Segurança) prevê comunicação à ANPD e aos titulares em **3 dias úteis** a partir do conhecimento de que o incidente afetou dados pessoais, quando houver risco ou dano relevante. **NEEDS LEGAL VALIDATION** dos critérios e do conteúdo da comunicação.
5. **Registro**: manter registro do incidente (a mesma resolução exige registro de incidentes, inclusive não comunicados — **NEEDS LEGAL VALIDATION** do prazo de guarda).
6. **Pós-mortem** sem culpados, com ações corretivas no backlog.

Fontes:
- Resolução CD/ANPD nº 15/2024 — https://www.gov.br/anpd/pt-br/acesso-a-informacao/institucional/atos-normativos/regulamentacoes_anpd
- LGPD art. 46–49 (segurança e comunicação de incidentes) — https://www.planalto.gov.br/ccivil_03/_ato2015-2018/2018/lei/l13709.htm
- OWASP Top 10 2021 — https://owasp.org/Top10/
- Documentação ASP.NET Core Security — https://learn.microsoft.com/aspnet/core/security/

## 21. Pendências

| Item | Status |
|---|---|
| Domínios exatos para CSP do SDK de pagamento | NEEDS VALIDATION |
| Syncfusion e `style-src 'unsafe-inline'` | NEEDS VALIDATION |
| Passkeys no Identity .NET 10 | NEEDS VALIDATION |
| Armazenamento de recovery codes (hash ou claro) na versão atual do Identity | NEEDS VALIDATION |
| CAPTCHA, scanner de imagem, storage de objetos, secret manager | NEEDS DECISION (dependem de D7 — cloud) |
| Critérios de comunicação de incidente | NEEDS LEGAL VALIDATION |
