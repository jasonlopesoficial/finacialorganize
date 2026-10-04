#!/usr/bin/env bash
# Restaura um backup cifrado em um banco (padrão: o de produção). APAGA o conteúdo atual do banco de destino.
# Uso: ./scripts/restore.sh <arquivo.dump.gpg> [contêiner-destino] [banco-destino]
# Ensaio sem tocar produção: suba um postgres temporário e informe o contêiner dele (docs/24-deployment.md §11).
set -euo pipefail
cd "$(dirname "$0")/.."
set -a; . ./.env; set +a

file="${1:?Informe o arquivo .dump.gpg}"
target_container="${2:-financialapp-db}"
target_db="${3:-$POSTGRES_DB}"
passphrase_file="${BACKUP_PASSPHRASE_FILE:?Defina BACKUP_PASSPHRASE_FILE no .env}"

if [ "$target_container" = "financialapp-db" ] && [ "${CONFIRM_PRODUCTION_RESTORE:-}" != "sim" ]; then
  echo "Restauração no banco de produção exige CONFIRM_PRODUCTION_RESTORE=sim (e a app parada)." >&2
  exit 1
fi

gpg --batch --decrypt --passphrase-file "$passphrase_file" "$file" \
  | docker exec -i "$target_container" pg_restore -U "$POSTGRES_USER" -d "$target_db" --clean --if-exists --no-owner --exit-on-error
echo "Restaurado em $target_container/$target_db."
