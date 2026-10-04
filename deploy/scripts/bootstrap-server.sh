#!/usr/bin/env bash
# Preparação inicial do VPS Ubuntu (ADR-016), executar como root uma única vez.
# Docker, firewall (22/80/443), fail2ban, atualizações automáticas de segurança, usuário de deploy sem senha.
# Uso: sudo ./bootstrap-server.sh "<chave pública SSH do GitHub Actions>"
set -euo pipefail
deploy_key="${1:?Informe a chave pública SSH usada pelo GitHub Actions}"

apt-get update
apt-get install -y ca-certificates curl gnupg ufw fail2ban unattended-upgrades rclone

# Docker (repositório oficial).
install -m 0755 -d /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
chmod a+r /etc/apt/keyrings/docker.asc
. /etc/os-release
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $VERSION_CODENAME stable" > /etc/apt/sources.list.d/docker.list
apt-get update
apt-get install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin

# Firewall: só SSH, HTTP e HTTPS.
ufw default deny incoming
ufw default allow outgoing
ufw allow 22/tcp
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp
ufw --force enable

# SSH só por chave.
sed -i 's/^#\?PasswordAuthentication .*/PasswordAuthentication no/' /etc/ssh/sshd_config
sed -i 's/^#\?PermitRootLogin .*/PermitRootLogin prohibit-password/' /etc/ssh/sshd_config
systemctl reload ssh || systemctl reload sshd

systemctl enable --now fail2ban
dpkg-reconfigure -f noninteractive unattended-upgrades

# Usuário de deploy (grupo docker) e pasta da aplicação.
id deploy >/dev/null 2>&1 || useradd -m -s /bin/bash -G docker deploy
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
echo "$deploy_key" > /home/deploy/.ssh/authorized_keys
chown deploy:deploy /home/deploy/.ssh/authorized_keys
chmod 600 /home/deploy/.ssh/authorized_keys
install -d -m 750 -o deploy -g deploy /opt/financialapp /opt/financialapp/secrets /opt/financialapp/backups

echo "Pronto. Próximos passos em docs/24-deployment.md §10 (copiar deploy/, .env, certificado e agendar o backup)."
