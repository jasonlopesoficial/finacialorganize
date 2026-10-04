#!/usr/bin/env bash
# Gera o certificado que cifra as chaves de Data Protection em repouso (uma vez por ambiente).
# Guarde a senha no .env (DATAPROTECTION_CERT_PASSWORD) e uma cópia do .pfx + senha fora do servidor:
# sem eles, cookies e dados protegidos não podem ser lidos após uma restauração.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p secrets && chmod 700 secrets
password="$(openssl rand -base64 32)"
openssl req -x509 -newkey rsa:4096 -sha256 -days 3650 -nodes \
  -subj "/CN=financialapp-dataprotection" -keyout secrets/dp.key -out secrets/dp.crt 2>/dev/null
openssl pkcs12 -export -out secrets/dataprotection.pfx -inkey secrets/dp.key -in secrets/dp.crt -passout "pass:$password"
rm -f secrets/dp.key secrets/dp.crt
chmod 600 secrets/dataprotection.pfx
echo "Certificado: secrets/dataprotection.pfx"
echo "Adicione ao .env:  DATAPROTECTION_CERT_PASSWORD=$password"
