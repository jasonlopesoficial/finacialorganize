#!/usr/bin/env bash
# Backup do PostgreSQL (ADR-016): pg_dump em formato custom, cifrado com GPG (AES-256), cópia fora do servidor via
# rclone e retenção local/remota. Uso: ./scripts/backup.sh [rótulo]   (cron diário: ver docs/24-deployment.md)
set -euo pipefail
cd "$(dirname "$0")/.."
set -a; . ./.env; set +a

label="${1:-daily}"
db_container="${BACKUP_DB_CONTAINER:-financialapp-db}"
dir="${BACKUP_DIR:-./backups}"
passphrase_file="${BACKUP_PASSPHRASE_FILE:?Defina BACKUP_PASSPHRASE_FILE no .env}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
file="$dir/financialapp-$stamp-$label.dump.gpg"

[ -s "$passphrase_file" ] || { echo "Arquivo de frase-senha vazio ou ausente: $passphrase_file" >&2; exit 1; }
mkdir -p "$dir"
chmod 700 "$dir"

# O dump nunca toca o disco em texto puro: sai do contêiner direto para a cifra.
docker exec "$db_container" pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc --no-owner \
  | gpg --batch --yes --symmetric --cipher-algo AES256 --passphrase-file "$passphrase_file" -o "$file"
chmod 600 "$file"
echo "Backup local: $file ($(du -h "$file" | cut -f1))"

if [ -n "${BACKUP_REMOTE:-}" ]; then
  rclone copy "$file" "$BACKUP_REMOTE/" --immutable
  rclone delete "$BACKUP_REMOTE/" --min-age "${BACKUP_REMOTE_DAYS:-30}d" --include "financialapp-*.dump.gpg"
  echo "Cópia remota: $BACKUP_REMOTE"
else
  echo "AVISO: BACKUP_REMOTE vazio — backup só neste servidor (defina o destino externo)." >&2
fi

find "$dir" -name "financialapp-*.dump.gpg" -mtime +"${BACKUP_LOCAL_DAYS:-7}" -delete
