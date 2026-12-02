#!/usr/bin/env bash
# Sets up the Nthplace relay on a fresh Ubuntu server (docs/relay.md).
#
#   1. Point a DNS name at the server (an A record), e.g. relay.example.com
#   2. From the PC, in the repository folder:
#        scp -r relay root@SERVER:/opt/nthplace-relay
#        ssh root@SERVER bash /opt/nthplace-relay/setup.sh relay.example.com
#
# It installs Node and Caddy, runs the relay as its own unprivileged user under
# systemd, and has Caddy serve it over TLS (the certificate is fetched and
# renewed automatically). Safe to run again after copying a newer relay over.
set -euo pipefail

NAME="${1:-}"
if [ -z "$NAME" ]; then echo "usage: setup.sh <dns name, such as relay.example.com>"; exit 1; fi
if [ "$(id -u)" != "0" ]; then echo "run this as root"; exit 1; fi
DIR=/opt/nthplace-relay
if [ ! -f "$DIR/server.mjs" ]; then echo "copy the relay folder to $DIR first"; exit 1; fi

export DEBIAN_FRONTEND=noninteractive
apt-get update -y
apt-get install -y curl ca-certificates gnupg debian-keyring debian-archive-keyring apt-transport-https ufw

# Node 22 (from NodeSource) and Caddy (from its own repository).
if ! command -v node >/dev/null || [ "$(node -p 'process.versions.node.split(".")[0]')" -lt 20 ]; then
  curl -fsSL https://deb.nodesource.com/setup_22.x | bash -
  apt-get install -y nodejs
fi
if ! command -v caddy >/dev/null; then
  curl -1sLf https://dl.cloudsmith.io/public/caddy/stable/gpg.key | gpg --dearmor -o /usr/share/keyrings/caddy-stable-archive-keyring.gpg
  curl -1sLf https://dl.cloudsmith.io/public/caddy/stable/debian.deb.txt > /etc/apt/sources.list.d/caddy-stable.list
  apt-get update -y
  apt-get install -y caddy
fi

# The relay runs as a user that owns nothing and can log in nowhere.
id nthplace-relay >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin nthplace-relay
cd "$DIR"
npm install --omit=dev --no-audit --no-fund
# Files copied from a Windows PC can arrive readable by root only; the relay's
# own user must be able to read them (but never write them).
chown -R root:root "$DIR"
chmod -R a+rX,go-w "$DIR"

cat > /etc/systemd/system/nthplace-relay.service <<UNIT
[Unit]
Description=Nthplace relay
After=network.target

[Service]
User=nthplace-relay
WorkingDirectory=$DIR
Environment=PORT=8787
Environment=HOST=127.0.0.1
ExecStart=/usr/bin/node $DIR/server.mjs
Restart=always
RestartSec=2
NoNewPrivileges=true
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
MemoryMax=300M

[Install]
WantedBy=multi-user.target
UNIT

cat > /etc/caddy/Caddyfile <<CADDY
$NAME {
    reverse_proxy 127.0.0.1:8787
}
CADDY

# Only SSH and the web ports are open; the relay itself listens on this machine only.
ufw allow OpenSSH >/dev/null
ufw allow 80/tcp >/dev/null
ufw allow 443/tcp >/dev/null
ufw --force enable >/dev/null

# A server set up before the rename runs the relay as "orrery-relay" on the same
# port: stop it and take its unit away, so the two do not fight over the port.
if systemctl list-unit-files | grep -q '^orrery-relay\.service'; then
  systemctl disable --now orrery-relay || true
  rm -f /etc/systemd/system/orrery-relay.service
fi
systemctl daemon-reload
systemctl enable --now nthplace-relay
systemctl restart nthplace-relay
systemctl reload caddy || systemctl restart caddy

sleep 3
echo
systemctl is-active nthplace-relay && echo "relay: running"
echo "Check from anywhere:  curl https://$NAME/health   (should print: nthplace relay)"
echo "The web app is at:    https://$NAME/"
echo "Then on the PC, put this in relay.json in the settings folder (~/.nthplace, or ~/.orrery on a PC set up before the rename) and restart Nthplace:"
echo "  {\"url\": \"wss://$NAME\"}"
