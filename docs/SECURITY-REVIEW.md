# Revisão de segurança do MVP-β (T-159)

> Data: 2026-10-03 · Referência: OWASP ASVS 4.0.3 nível 1 (resumo por capítulo) · Escopo: código do repositório e contêiner local.
> Não substitui teste de intrusão por terceiro, recomendado antes do lançamento público.

## 1. Situação por área

| Área (ASVS) | Situação | Evidência |
|---|---|---|
| V2 Autenticação | Atende | Senha mínima de 12 caracteres com lista de senhas comuns (NIST 800-63B), bloqueio após 5 falhas por 15 min com aviso por e-mail, mensagem genérica de erro, e-mail confirmado, 2FA TOTP com códigos de recuperação guardados em hash, limite de requisições nas rotas de autenticação |
| V3 Sessão | Atende | Cookie `__Host-` HttpOnly, Secure (fora de dev), SameSite=Lax, 14 dias deslizantes; security stamp revalidado a cada 5 min (cookies e circuitos Blazor); "sair de todos os outros dispositivos" (FIN-006); troca de senha encerra outras sessões |
| V4 Controle de acesso | Atende | Autorização no servidor a cada caso de uso (papel no workspace + estado da assinatura); isolamento por workspace em quatro camadas (contexto revalidado, filtro global, interceptor de gravação, FKs compostas) com testes por módulo; `IgnoreQueryFilters` só em código na allowlist (teste de arquitetura); área `/admin` exige papel da plataforma e 2FA na sessão, e por teste de arquitetura não depende de tipos financeiros |
| V5 Validação e codificação | Atende | FluentValidation + invariantes de domínio; Razor codifica a saída; sem SQL montado à mão (EF Core parametrizado); regras de categorização sem regex de usuário (ReDoS); leitor OFX com tempo limite nas expressões |
| V7 Erros e logs | Atende | Logs estruturados só com identificadores; nenhum template com e-mail, senha, token, PAN ou valores; corpo de e-mail nunca logado; auditoria das operações críticas (login, senha, 2FA, convites, membros, assinatura, dívidas, importações, privacidade, admin) |
| V8 Proteção de dados | Atende, com pendências | Cartão da assinatura tokenizado no gateway (só bandeira e 4 últimos dígitos); exportação e exclusão de conta (LGPD); arquivo de importação não é guardado; token de exportação só em hash. **Pendente:** chaves de Data Protection cifradas em repouso dependem da nuvem (D7) |
| V9 Comunicação | Depende do deploy | HSTS e redirecionamento HTTPS fora de dev; TLS termina no proxy da hospedagem (D7) |
| V12 Arquivos | Atende | Upload só OFX/CSV, até 5 MB e 5.000 linhas, lido em memória e descartado; download da exportação só para o titular logado com token de 24 h |
| V13 API | Atende | Cookie + JSON: requisição de outro site exige preflight (sem CORS liberado); upload da API em JSON (não multipart) pelo mesmo motivo; ProblemDetails sem detalhes internos |
| V14 Configuração | Atende, com pendências | Segredos só por variável de ambiente (`.env` fora do git); cabeçalhos `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`; **CSP passou a ser aplicada também fora de desenvolvimento** (antes só relatada), com nonce no script inline; nenhum pacote com vulnerabilidade conhecida (`dotnet list package --vulnerable`, 2026-10-03). **Pendente:** `AllowedHosts` restrito ao domínio de produção (D7) |

## 2. Achados desta revisão

| # | Achado | Tratamento |
|---|---|---|
| 1 | CSP em produção só em modo relatório | Corrigido: aplicada por padrão (`Security:Headers:EnforceContentSecurityPolicy`) |
| 2 | Página de acesso negado inexistente (redirecionamento para 404) | Corrigido: `/Account/AccessDenied` |
| 3 | Painel do Hangfire sem autorização fora de dev | Corrigido: só PlatformAdmin com 2FA na sessão |
| 4 | `style-src 'unsafe-inline'` exigido pelos estilos do Syncfusion | Aceito por ora (NEEDS VALIDATION para remover); scripts seguem só com nonce |
| 5 | Modal de licença do Syncfusion bloqueado pela CSP sem chave | Mitigado: gráficos só aparecem com `SYNCFUSION_LICENSE_KEY` (D3) |
| 6 | `AllowedHosts: *` | Restringir no deploy (D7) |

## 3. Antes do lançamento

- Teste de intrusão externo e varredura dinâmica (OWASP ZAP) contra o ambiente de staging (depende de D7).
- Revisão jurídica dos textos legais e dos prazos de retenção (ver `docs/PENDENCIAS.md`).
- Rotação e guarda dos segredos no gerenciador da nuvem escolhida (D7).
