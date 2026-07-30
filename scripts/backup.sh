#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
timestamp="$(date -u +%Y%m%dT%H%M%SZ)"
destination="${1:-${repository_root}/backups/switchyard-${timestamp}.dump}"
database="${POSTGRES_DB:-switchyard}"
user="${POSTGRES_USER:-switchyard}"

mkdir -p "$(dirname "${destination}")"
cd "${repository_root}"
docker compose exec -T postgres pg_dump --format=custom --no-owner --no-acl --username="${user}" --dbname="${database}" > "${destination}"
pg_restore --list "${destination}" >/dev/null 2>&1 || docker compose exec -T postgres pg_restore --list < "${destination}" >/dev/null
printf 'Backup verified: %s\n' "${destination}"
