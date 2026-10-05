#!/usr/bin/env bash
# Backup do PostgreSQL (ADR-016) e dos anexos (ADR-017): pg_dump em formato custom e tar do volume de anexos, ambos
# cifrados com GPG (AES-256), cópia fora do servidor via rclone e retenção local/remota.
# Uso: ./scripts/backup.sh [rótulo]   (cron diário: ver docs/24-deployment.md)
set -euo pipefail
cd "$(dirname "$0")/.."
set -a; . ./.env; set +a

label="${1:-daily}"
db_container="${BACKUP_DB_CONTAINER:-financialapp-db}"
app_container="${BACKUP_APP_CONTAINER:-financialapp-app}"
attachments_path="/var/lib/financialapp/attachments"
dir="${BACKUP_DIR:-./backups}"
passphrase_file="${BACKUP_PASSPHRASE_FILE:?Defina BACKUP_PASSPHRASE_FILE no .env}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
file="$dir/financialapp-$stamp-$label.dump.gpg"
attachments_file="$dir/financialapp-attachments-$stamp-$label.tar.gz.gpg"

[ -s "$passphrase_file" ] || { echo "Arquivo de frase-senha vazio ou ausente: $passphrase_file" >&2; exit 1; }
mkdir -p "$dir"
chmod 700 "$dir"

# O dump nunca toca o disco em texto puro: sai do contêiner direto para a cifra.
docker exec "$db_container" pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc --no-owner \
  | gpg --batch --yes --symmetric --cipher-algo AES256 --passphrase-file "$passphrase_file" -o "$file"
chmod 600 "$file"
echo "Backup local: $file ($(du -h "$file" | cut -f1))"

# Anexos: o tar sai do contêiner da app direto para a cifra, como o dump (a imagem não tem gzip: compacta aqui).
# Sem a app no ar (primeiro deploy) não há anexos a copiar.
if docker exec "$app_container" test -d "$attachments_path" 2>/dev/null; then
  docker exec "$app_container" tar -C "$attachments_path" -cf - . \
    | gzip -c \
    | gpg --batch --yes --symmetric --cipher-algo AES256 --passphrase-file "$passphrase_file" -o "$attachments_file"
  chmod 600 "$attachments_file"
  echo "Backup dos anexos: $attachments_file ($(du -h "$attachments_file" | cut -f1))"
else
  attachments_file=""
  echo "AVISO: contêiner $app_container fora do ar — anexos não copiados neste backup." >&2
fi

if [ -n "${BACKUP_REMOTE:-}" ]; then
  rclone copy "$file" "$BACKUP_REMOTE/" --immutable
  [ -z "$attachments_file" ] || rclone copy "$attachments_file" "$BACKUP_REMOTE/" --immutable
  rclone delete "$BACKUP_REMOTE/" --min-age "${BACKUP_REMOTE_DAYS:-30}d" --include "financialapp-*.gpg"
  echo "Cópia remota: $BACKUP_REMOTE"
else
  echo "AVISO: BACKUP_REMOTE vazio — backup só neste servidor (defina o destino externo)." >&2
fi

find "$dir" -name "financialapp-*.gpg" -mtime +"${BACKUP_LOCAL_DAYS:-7}" -delete
