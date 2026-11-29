#!/usr/bin/env bash
# One-time setup of the hosted competition stack on a fresh Ubuntu 24.04 EC2 server.
#   sudo bash bootstrap.sh <site-host, e.g. 1-2-3-4.sslip.io> <google-oauth-web-client-id>
# Before running: copy the engine shape model to ~/feature_classifier.joblib (it is not in git).
# Secrets are generated here, written to deploy/aws/.env (mode 600) and never printed.
set -euo pipefail
SITE_HOST="${1:?site host}"; GOOGLE_CLIENT_ID="${2:?google client id}"
REPO=https://github.com/9amole/urbanova-buildhybridai.git
APP=/opt/urbanova
USER_HOME=$(getent passwd "${SUDO_USER:-ubuntu}" | cut -d: -f6)

export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -y -q docker.io docker-compose-v2 git openssl
systemctl enable --now docker

if [ ! -d "$APP/.git" ]; then git clone --depth 1 "$REPO" "$APP"; else git -C "$APP" pull --ff-only; fi
install -m 644 "$USER_HOME/feature_classifier.joblib" "$APP/ai-engine/urbanova/models/feature_classifier.joblib"
# Deployment files copied next to this script win over the repo's (so a deploy can run before they are pushed).
SRC_DIR="$(cd "$(dirname "$0")" && pwd)"
if [ "$SRC_DIR" != "$APP/deploy/aws" ]; then mkdir -p "$APP/deploy/aws"; cp -f "$SRC_DIR"/{docker-compose.prod.yml,Caddyfile,engine.Dockerfile,engine.Dockerfile.dockerignore,migrate.sql} "$APP/deploy/aws/"; fi

ENV="$APP/deploy/aws/.env"
if [ ! -f "$ENV" ]; then
  umask 077
  rnd() { openssl rand -base64 48 | tr -d '\n/+=' | cut -c1-"$1"; }
  {
    echo "SITE_HOST=$SITE_HOST"
    echo "GOOGLE_CLIENT_ID=$GOOGLE_CLIENT_ID"
    echo "SQL_SA_PASSWORD=Ub$(rnd 30)!9"
    echo "JWT_KEY=$(rnd 64)"
    echo "OTP_HASH_KEY=$(rnd 48)"
    echo "BRIDGE_KEY=$(rnd 48)"
  } > "$ENV"
  chmod 600 "$ENV"
  echo "Generated $ENV (not shown)."
fi

cd "$APP"
DC="docker compose -f deploy/aws/docker-compose.prod.yml --env-file deploy/aws/.env"
$DC up -d sqlserver
echo "Waiting for SQL Server..."
for i in $(seq 1 60); do
  [ "$(docker inspect -f '{{.State.Health.Status}}' urbanova-sqlserver-1 2>/dev/null)" = healthy ] && break; sleep 5
done
SA=$(grep '^SQL_SA_PASSWORD=' "$ENV" | cut -d= -f2-)
docker cp deploy/aws/migrate.sql urbanova-sqlserver-1:/tmp/migrate.sql
docker exec -e SQLCMDPASSWORD="$SA" urbanova-sqlserver-1 /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b \
  -Q "IF DB_ID('Urbanova') IS NULL CREATE DATABASE Urbanova"
docker exec -e SQLCMDPASSWORD="$SA" urbanova-sqlserver-1 /opt/mssql-tools18/bin/sqlcmd -C -I -S localhost -U sa -d Urbanova -b -i /tmp/migrate.sql > /dev/null
echo "Database ready."
$DC up -d --build
$DC ps
echo "Done. https://$SITE_HOST/ (the API answers under /api/...)"
