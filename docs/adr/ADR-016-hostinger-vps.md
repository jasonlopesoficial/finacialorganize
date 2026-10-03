# ADR-016 — Hospedagem em VPS da Hostinger com Docker Compose (D7)

- **Status:** Aceito
- **Data:** 2026-10-03
- **Decisão de:** responsável pelo produto (conta existente na Hostinger)
- **Relacionados:** `docs/24-deployment.md`, `docs/SECURITY-REVIEW.md`

## Context
Blazor Server mantém uma conexão SignalR por usuário: a latência entre navegador e servidor afeta cada interação, então o servidor deve ficar no Brasil. As alternativas avaliadas foram Azure Container Apps + PostgreSQL gerenciado (São Paulo), AWS (sa-east-1) e VPS. O responsável já tem conta na Hostinger.

## Decision
**VPS KVM da Hostinger no datacenter de São Paulo**, com a mesma composição de contêineres usada no desenvolvimento, adaptada para produção:

- **Plano:** VPS KVM (não hospedagem compartilhada, que não roda .NET nem Docker). Tamanho inicial sugerido: 2 vCPU e 8 GB de RAM (app + PostgreSQL + jobs no mesmo servidor). Datacenter **São Paulo** escolhido e conferido na contratação (NEEDS VALIDATION: há relatos divergentes sobre a disponibilidade).
- **Contêineres:** `proxy` (Caddy, HTTPS automático com Let's Encrypt e WebSockets), `app` (imagem do repositório), `postgres` (17, só na rede interna, sem porta pública).
- **Instância única** da aplicação: sem necessidade de afinidade de sessão nem de backplane SignalR no início.
- **Segredos** em arquivo `.env` no servidor (permissão 600, fora do repositório).
- **Chaves de Data Protection:** já persistidas no banco; em produção protegidas por certificado X.509 montado no contêiner (`ProtectKeysWithCertificate`), no lugar de um KMS.
- **Backups:** `pg_dump` diário cifrado, com cópia fora do servidor (destino a definir: armazenamento de objetos S3 compatível ou outro) e restauração testada; snapshots da Hostinger como camada extra.
- **Deploy:** GitHub Actions constrói a imagem, publica no GitHub Container Registry e atualiza o servidor por SSH (`docker compose pull && up -d`). Migrations como passo separado e explícito, nunca automático na subida (`Database:MigrateOnStartup=false`).
- **Endurecimento:** firewall só com 22/80/443, SSH só por chave, fail2ban, atualizações automáticas de segurança do sistema.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Azure Container Apps + PostgreSQL gerenciado | Backups, patches do banco e Key Vault gerenciados | Custo maior; nova conta e curva de aprendizado |
| AWS (sa-east-1) | Equivalente técnico | Mesmo que acima, com mais configuração para .NET |
| VPS Hostinger (escolhida) | Custo menor; conta existente; controle total | Operamos backups, atualizações, monitoramento e recuperação |

## Consequences
- Somos responsáveis por backup, restauração, atualizações e monitoramento: entram como tarefas do T-158 (roteiro de restauração testado antes do lançamento).
- Ponto único de falha (um servidor). Aceitável no lançamento controlado; evolução: banco gerenciado ou segundo servidor quando houver volume.
- Domínio próprio necessário para o HTTPS (depende do nome comercial).
- `AllowedHosts` restrito ao domínio de produção.
