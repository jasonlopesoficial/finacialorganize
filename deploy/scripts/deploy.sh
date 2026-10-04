#!/usr/bin/env bash
# Deploy de uma versão (chamado pelo GitHub Actions por SSH, ou à mão): backup → pull → migrações → subida → saúde.
# Uso: ./scripts/deploy.sh <versão>   (versão = tag da imagem, ex.: sha do commit)
set -euo pipefail
cd "$(dirname "$0")/.."

version="${1:?Informe a versão (tag da imagem)}"
sed -i.bak "s/^APP_VERSION=.*/APP_VERSION=$version/" .env && rm -f .env.bak
set -a; . ./.env; set +a
compose="docker compose -f docker-compose.prod.yml"

echo "==> Imagens $IMAGE_REPOSITORY:$version"
$compose pull app
$compose --profile tools pull migrator

# Backup antes de migrar (só se o banco já existir; na primeira subida não há o que salvar).
if docker ps --format '{{.Names}}' | grep -q '^financialapp-db$'; then
  echo "==> Backup pré-deploy"
  ./scripts/backup.sh "pre-$version"
fi

echo "==> Banco e migrações"
$compose up -d postgres
$compose --profile tools run --rm migrator

echo "==> Aplicação e proxy"
$compose up -d --remove-orphans app proxy

echo "==> Saúde"
for i in $(seq 1 30); do
  if $compose exec -T proxy wget -qO- --header "Host: $DOMAIN" http://financialapp-app:8080/health/ready >/dev/null 2>&1; then
    echo "Pronto: versão $version no ar."
    docker image prune -f >/dev/null
    exit 0
  fi
  sleep 2
done
echo "A aplicação não ficou pronta em 60 s. Logs: $compose logs --tail 200 app" >&2
exit 1
