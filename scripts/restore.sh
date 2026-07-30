#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 2 || "$2" != "--confirm" ]]; then
  printf 'Usage: %s /absolute/path/to/backup.dump --confirm\n' "$0" >&2
  exit 2
fi

backup_file="$1"
if [[ ! -f "${backup_file}" ]]; then
  printf 'Backup does not exist: %s\n' "${backup_file}" >&2
  exit 2
fi

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
database="${POSTGRES_DB:-switchyard}"
user="${POSTGRES_USER:-switchyard}"
cd "${repository_root}"
docker compose exec -T postgres pg_restore --list < "${backup_file}" >/dev/null
docker compose stop api worker
docker compose exec -T postgres pg_restore --clean --if-exists --no-owner --no-acl --username="${user}" --dbname="${database}" < "${backup_file}"
docker compose up -d --wait api worker
printf 'Restore completed and services restarted from: %s\n' "${backup_file}"
