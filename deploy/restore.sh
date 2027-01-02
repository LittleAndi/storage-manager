#!/bin/bash
# Lists the copies of the database, or replaces the database with one of them. See README.md.
#   NAMESPACE=storage-manager-test ./restore.sh
#   NAMESPACE=storage-manager-test ./restore.sh storage-manager-20270101-001502.dump
set -euo pipefail
: "${NAMESPACE:?Say which environment: NAMESPACE=storage-manager-test (test) or NAMESPACE=storage-manager (live)}"

file="${1:-}"
kube() { kubectl -n "$NAMESPACE" "$@"; }

# Runs a command in the same kind of pod as the nightly backup
run() {
  kube delete job restore --ignore-not-found > /dev/null
  kube create job restore --from=cronjob/backup --dry-run=client -o json |
    kubectl patch --local -f - --type=json -o json -p "[
      {\"op\": \"replace\", \"path\": \"/spec/backoffLimit\", \"value\": 0},
      {\"op\": \"replace\", \"path\": \"/spec/template/spec/containers/0/command\", \"value\": $1}
    ]" | kube create -f - > /dev/null
  while [ "$(kube get job restore -o jsonpath='{.status.succeeded}{.status.failed}')" = "" ]; do sleep 2; done
  kube logs job/restore
  [ "$(kube get job restore -o jsonpath='{.status.succeeded}')" = 1 ]
}

if [ -z "$file" ]; then
  run '["ls", "-l", "/backups"]'
  exit
fi
if [[ ! "$file" =~ ^[A-Za-z0-9.-]+$ ]]; then
  echo "Give only the name of the file, without a folder" >&2
  exit 1
fi

# Checked before the app is stopped
run "[\"pg_restore\", \"--list\", \"--file=/dev/null\", \"/backups/$file\"]"

# The database can't be replaced while something is connected to it
kube scale deploy/storage-manager deploy/postgres-exporter --replicas=0
kube wait --for=delete pod -l 'app in (storage-manager, postgres-exporter)' --timeout=120s
run "[\"pg_restore\", \"--dbname=postgres\", \"--clean\", \"--if-exists\", \"--create\", \"--exit-on-error\", \"/backups/$file\"]" || {
  echo "The restore failed. The app is still stopped." >&2
  exit 1
}
kube scale deploy/storage-manager deploy/postgres-exporter --replicas=1
kube rollout status deploy/storage-manager --timeout=300s
echo "Restored $file"
