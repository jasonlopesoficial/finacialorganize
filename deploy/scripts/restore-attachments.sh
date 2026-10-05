#!/usr/bin/env bash
# Restaura os anexos (ADR-017) de um backup cifrado no volume da app. Arquivos com o mesmo nome são sobrescritos;
# os demais ficam. Restaure junto o dump do banco do mesmo horário (scripts/restore.sh), para registros e arquivos baterem.
# Uso: ./scripts/restore-attachments.sh <financialapp-attachments-....tar.gz.gpg> [contêiner-da-app]
set -euo pipefail
cd "$(dirname "$0")/.."
set -a; . ./.env; set +a

file="${1:?Informe o arquivo .tar.gz.gpg}"
app_container="${2:-financialapp-app}"
passphrase_file="${BACKUP_PASSPHRASE_FILE:?Defina BACKUP_PASSPHRASE_FILE no .env}"

if [ "$app_container" = "financialapp-app" ] && [ "${CONFIRM_PRODUCTION_RESTORE:-}" != "sim" ]; then
  echo "Restauração em produção exige CONFIRM_PRODUCTION_RESTORE=sim." >&2
  exit 1
fi

gpg --batch --decrypt --passphrase-file "$passphrase_file" "$file" \
  | gunzip -c \
  | docker exec -i "$app_container" tar -C /var/lib/financialapp/attachments -xf -
echo "Anexos restaurados em $app_container."
