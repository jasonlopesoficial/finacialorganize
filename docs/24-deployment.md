# 24 — Implantação, Ambientes e CI/CD

> Cloud ainda **não definida** (decisão D7 em [`ANALYSIS.md`](ANALYSIS.md)). Este documento é container-first e neutro de fornecedor.

## 1. Ambientes
| Ambiente | Finalidade | Dados | Gateway de pagamento | E-mail |
|---|---|---|---|---|
| Development | máquina do desenvolvedor (Docker Compose) | sintéticos (seed) | `FakePaymentGateway` | captura local (ex.: Mailpit) ou console |
| Staging | homologação, testes E2E, validação de integrações | sintéticos; **nunca** dados reais de clientes | sandbox do provedor | sandbox / domínio de teste |
| Production | clientes | reais | produção | provedor real |

Regras: cada ambiente com banco, secrets e chaves de Data Protection próprios; promoção da **mesma imagem** de container de Staging para Production; nenhum acesso de desenvolvedores a dados de produção sem processo registrado.

## 2. Configuração e secrets
- Hierarquia: `appsettings.json` (defaults sem segredo) → `appsettings.{Environment}.json` → variáveis de ambiente → secret manager da cloud.
- Desenvolvimento: `dotnet user-secrets` ou `.env` local (ignorado pelo git).
- Variáveis seguem o padrão de configuração do ASP.NET Core com `__` como separador (ex.: `ConnectionStrings__Default`).

### `.env.example` (versionado, sem valores reais)
| Variável | Exemplo | Descrição |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` | ambiente |
| `POSTGRES_DB` | `financialapp` | banco local |
| `POSTGRES_USER` | `financialapp` | usuário local |
| `POSTGRES_PASSWORD` | `change-me` | senha local (trocar) |
| `POSTGRES_PORT` | `5432` | porta exposta no host |
| `ConnectionStrings__Default` | `Host=postgres;Port=5432;Database=financialapp;Username=financialapp;Password=change-me` | conexão da aplicação |
| `SYNCFUSION_LICENSE_KEY` | *(vazio)* | chave Syncfusion |
| `Payments__Provider` | `Fake` | `Fake` \| `MercadoPago` \| `Stripe` |
| `Payments__MercadoPago__AccessToken` | *(vazio)* | somente sandbox em Staging |
| `Payments__MercadoPago__PublicKey` | *(vazio)* | chave pública para tokenização no navegador |
| `Payments__MercadoPago__WebhookSecret` | *(vazio)* | validação de assinatura do webhook (NEEDS VALIDATION do mecanismo) |
| `Email__Provider` | `Smtp` | provedor (D8) |
| `Email__Smtp__Host` / `__Port` | `mailpit` / `1025` | SMTP local |
| `Email__From` | `nao-responda@exemplo.local` | remetente |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | `http://localhost:4317` | coletor OTLP |
| `OTEL_SERVICE_NAME` | `financialapp-web` | nome do serviço |
| `APP_PORT` | `8080` | porta HTTP exposta do app |

## 3. Docker
- `Dockerfile` multi-stage (Fase 0): `mcr.microsoft.com/dotnet/sdk:10.0` para build/publish → `mcr.microsoft.com/dotnet/aspnet:10.0` para runtime; execução como usuário não-root; porta interna 8080; `HEALTHCHECK` não é necessário quando o orquestrador usa `/health/live`.
- Alternativa avaliada: container publish nativo do SDK (`dotnet publish /t:PublishContainer`), sem Dockerfile — NEEDS VALIDATION da preferência do time.
- `docker-compose.yml` local: serviços `app` e `postgres:17` (healthcheck `pg_isready`, volume nomeado). Redis **não** incluído.
- Opcionais de desenvolvimento (perfis do Compose, não obrigatórios): `mailpit` para e-mail e `aspire-dashboard` para telemetria — adicionados apenas quando a Fase correspondente for implementada.

## 4. Migrations
- EF Core migrations versionadas em `Infrastructure/Persistence/Migrations`.
- **Produção não aplica migrations no startup da aplicação.** Opções:
  1. **Migration bundle** (`dotnet ef migrations bundle`) executado como etapa do pipeline antes do deploy da nova versão (recomendado);
  2. script SQL idempotente (`dotnet ef migrations script --idempotent`) revisado e aplicado pelo pipeline.
- Desenvolvimento pode aplicar no startup (`Database.MigrateAsync`) atrás de flag de configuração.
- Regras: migrations **expand/contract** (aditivas primeiro; remoção de coluna só após a versão anterior sair de circulação); nunca editar migration já aplicada em Staging; toda migration revisada no PR.

## 5. Pipeline CI/CD (GitHub Actions — proposta)

```mermaid
flowchart LR
    pr["Pull Request"] --> restore["restore"] --> build["build (warnings = erro)"] --> fmt["dotnet format --verify-no-changes"]
    fmt --> unit["Unit tests"] --> arch["Architecture tests"] --> integ["Integration tests (Testcontainers)"]
    integ --> sec["Security checks"] --> cov["Cobertura + relatório"]
    main["Merge na main"] --> publish["publish"] --> image["container build + scan"] --> push["push para registry"]
    push --> stg["deploy Staging + migration bundle"] --> e2e["E2E Playwright (V1+)"] --> approve{"aprovação manual"} --> prod["deploy Production"]
```

| Etapa | Comando / ferramenta | Falha bloqueia? |
|---|---|---|
| Restore | `dotnet restore` (Central Package Management, lock files opcionais) | sim |
| Build | `dotnet build --no-restore -c Release` | sim |
| Formatação | `dotnet format --verify-no-changes` | sim |
| Testes unitários | `dotnet test tests/FinancialApp.UnitTests` | sim |
| Testes de arquitetura | `dotnet test tests/FinancialApp.ArchitectureTests` | sim |
| Testes de integração | `dotnet test tests/FinancialApp.IntegrationTests` (Docker disponível no runner) | sim |
| Pacotes vulneráveis | `dotnet list package --vulnerable --include-transitive` (falha se houver resultado) | sim (High/Critical) |
| SAST | GitHub CodeQL (`csharp`) | sim para alertas High+ |
| Secret scanning | GitHub secret scanning + push protection (ou gitleaks no CI) | sim |
| Dependências | Dependabot (NuGet, Docker, Actions) | PRs automáticos |
| Publish | `dotnet publish src/FinancialApp.Web -c Release` | sim |
| Imagem | build da imagem + scan (ex.: Trivy) | sim para Critical |
| Migrations | gerar bundle como artefato | sim |
| Deploy | Staging automático na `main`; Production com aprovação manual (GitHub Environments) | — |

Observações: CodeQL e secret scanning dependem do plano do GitHub para repositórios privados (NEEDS VALIDATION). Testcontainers exige Docker no runner (`ubuntu-latest` atende).

## 6. Estratégia de release
- Versionamento SemVer da aplicação; tag por release; changelog gerado a partir dos Conventional Commits.
- Deploy **rolling** (ou blue/green conforme D7) com readiness probe; afinidade de sessão obrigatória para Blazor Server com mais de uma instância.
- Feature flags para liberar funcionalidades independentemente do deploy.
- Rollback: reimplantar imagem anterior; migrations expand/contract garantem compatibilidade com a versão anterior.

## 7. Dados: backups e recuperação
- PostgreSQL gerenciado com **backup automático diário** e **PITR** (point-in-time recovery); retenção inicial de 30 dias (alinhar com `12-lgpd.md`).
- Teste de restauração **trimestral** documentado.
- Objetivos iniciais: RPO ≤ 15 min, RTO ≤ 4 h (NEEDS VALIDATION com o orçamento de infraestrutura).
- Backups criptografados; acesso restrito.
- Região: preferencialmente Brasil (NEEDS LEGAL VALIDATION sobre transferência internacional, ver `12-lgpd.md`).

## 8. Data Protection keys
- Persistidas no PostgreSQL (`PersistKeysToDbContext`) para cookies e antiforgery válidos entre instâncias e reinícios.
- Em produção, chaves protegidas em repouso por certificado ou KMS da cloud (`ProtectKeysWith...`) — definição junto com D7.
- Nome da aplicação fixo (`SetApplicationName`) para isolamento entre ambientes.

## 9. Segurança operacional
- TLS terminado no balanceador/ingress, HSTS habilitado, HTTP redireciona para HTTPS.
- Containers não-root, sistema de arquivos somente leitura quando possível.
- Banco sem exposição pública; acesso apenas da rede da aplicação.
- Rotação de secrets documentada (gateway, e-mail, Syncfusion, banco).
- Atualização mensal de patches do runtime .NET e da imagem base.

## 10. Decisões pendentes
| ID | Tema | Opções |
|---|---|---|
| D7 | Cloud | Azure (App Service/Container Apps + Azure Database for PostgreSQL), AWS (ECS/App Runner + RDS), VPS + Docker |
| D9 | Error tracking | Sentry, Application Insights, Seq |
| — | Registry de imagens | GHCR, ACR, ECR |
| — | Dockerfile × SDK container publish | ver §3 |

## Lições de build da imagem (2026-10-02)

- `.dockerignore` deve usar `**/obj` e `**/bin` **sem barra final**; com barra, o Docker copiava o `obj` do host e o manifesto de assets apontava para caminhos do Mac.
- O `dotnet publish` precisa restaurar com o código-fonte presente: o SDK só referencia os assets do framework (`_framework/blazor.web.js`) quando vê arquivos `.razor`. O restore prévio (só `.csproj`) serve apenas de cache.
- O Dockerfile falha o build se `blazor.web*.js` não estiver publicado.
- `App__PublicBaseUrl` define a base dos links de e-mail; no compose, `http://localhost:${APP_PORT}`.
