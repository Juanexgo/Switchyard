#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
rehearsal_project="switchyard-rehearsal"
cd "${repository_root}"

restore_local_stack() {
  docker compose -p "${rehearsal_project}" --profile observability down --volumes --remove-orphans >/dev/null 2>&1 || true
  docker compose --profile observability up -d --wait >/dev/null
}
trap restore_local_stack EXIT

pnpm install --frozen-lockfile
docker compose --profile observability stop
docker compose -p "${rehearsal_project}" --profile observability down --volumes --remove-orphans
docker compose -p "${rehearsal_project}" up -d --wait --build postgres redis api worker web demo-store
pnpm test:load
pnpm test:e2e
printf 'Clean release rehearsal passed with fresh PostgreSQL and Redis volumes.\n'
