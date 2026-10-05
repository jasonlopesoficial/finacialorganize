# ADR-017 — Anexos em volume local do servidor

- **Status:** Aceito
- **Data:** 2026-10-04
- **Decisão de:** responsável pelo produto
- **Relacionados:** ADR-016, FIN-032, BR-TXN-013, `docs/11-security.md` §13, `docs/24-deployment.md` §11

## Context
FIN-032 permite anexar comprovantes (PDF e imagens, até 10 MB, até 5 por lançamento) às transações. A documentação previa um armazenamento de objetos privado (S3 compatível ou Azure Blob) com URL assinada, marcado como **NEEDS DECISION**. A produção roda numa única VPS (ADR-016), ainda sem destino externo de backup contratado.

## Decision
**Os arquivos ficam num volume Docker próprio no servidor**, montado no contêiner da aplicação em `/var/lib/financialapp/attachments` (`Attachments:RootPath`), fora do webroot.

- **Porta:** `IAttachmentStorage` (Application) com a implementação `LocalAttachmentStorage` (Infrastructure). Trocar por armazenamento de objetos no futuro é uma nova implementação, sem mudar os casos de uso.
- **Chaves:** geradas pela aplicação no formato `{workspaceId}/{attachmentId}` (Guids sem hífen), conferidas por expressão regular antes de virar caminho. O nome original só é guardado como metadado sanitizado.
- **Gravação:** em arquivo temporário e depois renomeada; se o registro no banco falhar, o arquivo é apagado.
- **Tipo real:** assinatura do arquivo (magic bytes) conferida no domínio e cruzada com a extensão; o `Content-Type` do navegador é ignorado.
- **Download:** endpoint autorizado `GET /api/v1/workspaces/{wid}/attachments/{aid}` (cookie da sessão + filtro de workspace), sempre com `Content-Disposition: attachment` e `X-Content-Type-Options: nosniff`. Não há URL assinada: o próprio endpoint faz a autorização a cada pedido.
- **Exclusão:** definitiva (registro e arquivo), sem lixeira: não há tela de restauração e guardar o comprovante sem uso só aumentaria a exposição de dados. Exclusão de conta e expurgo do espaço removem o diretório do workspace.
- **Backup:** `deploy/scripts/backup.sh` copia o volume com `tar`, compacta e cifra com a mesma frase-senha do dump do banco (GPG AES-256), no mesmo horário, e envia ao destino externo; `restore-attachments.sh` restaura.

## Alternatives
| Opção | Vantagens | Desvantagens |
|---|---|---|
| Volume local (escolhida) | Sem serviço novo nem custo; simples de operar numa VPS | Escala só com o disco do servidor; não serve a mais de uma instância; backup é nossa responsabilidade |
| S3 compatível (R2, B2, MinIO) | Durabilidade gerenciada, URL assinada, criptografia do provedor | Contratar serviço, chaves e configuração; latência e custo de saída |
| Banco de dados (`bytea`) | Backup único com o banco | Infla o banco e o dump; contraria BR-TXN-013 |

## Consequences
- O disco da VPS passa a crescer com os anexos: acompanhar o uso (limite teórico de 50 MB por lançamento).
- Criptografia em repouso depende do disco do servidor (**NEEDS VALIDATION**: confirmar se o VPS da Hostinger oferece disco cifrado; senão, avaliar cifrar os arquivos na aplicação). Os backups já saem cifrados.
- Antivírus continua futuro (ClamAV), como previsto em `docs/11-security.md`.
- Banco e arquivos são copiados em momentos próximos, mas não atômicos: um anexo enviado entre os dois passos pode ficar só num deles. Na restauração, um registro sem arquivo aparece como "Anexo não encontrado" no download.
- Mais de uma instância da aplicação exigirá migrar para armazenamento de objetos (nova implementação de `IAttachmentStorage`).
