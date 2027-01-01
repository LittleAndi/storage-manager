#!/bin/bash
# Copies everything from Supabase and Azure to the home lab, and only reads from them. See README.md.
#   NAMESPACE=storage-manager-test ./import.sh             fills an empty database
#   NAMESPACE=storage-manager-test ./import.sh --replace   deletes everything in the database first
# Nothing you type is shown, saved in the shell history or visible in the list of processes.
set -euo pipefail
: "${NAMESPACE:?Say which environment: NAMESPACE=storage-manager-test (test) or NAMESPACE=storage-manager (live)}"
cd "$(dirname "$0")"

case "${1:-}" in
  "") args='["import"]' ;;
  --replace) args='["import", "--replace"]' ;;
  *) echo "Unknown: $1" >&2; exit 1 ;;
esac
kube() { kubectl -n "$NAMESPACE" "$@"; }

# Supabase: Connect > Session pooler shows the host and the user
read -rp "Supabase host (session pooler, port 5432): " host
read -rp "Supabase user, for example postgres.abcdefgh: " user
read -rsp "Supabase database password: " password; echo
# Azure: the container > Shared access tokens, with only Read and List, for an hour
read -rsp "Blob SAS URL for the container with images: " images; echo

image=$(kube get deploy/storage-manager -o jsonpath='{.spec.template.spec.containers[?(@.name=="api")].image}')

clean_up() {
  kube delete job/import secret/import networkpolicy/import networkpolicy/import-to-postgres --ignore-not-found > /dev/null
  kube scale deploy/storage-manager --replicas=1
}
trap clean_up EXIT
kube delete job/import secret/import --ignore-not-found > /dev/null

encode() { printf %s "$1" | base64 | tr -d '\n'; }
source="Host=$host;Port=5432;Database=postgres;Username=$user;Password=\"${password//\"/\"\"}\";SslMode=Require;GssEncryptionMode=Disable"
printf '{"apiVersion":"v1","kind":"Secret","metadata":{"name":"import"},"data":{"supabase":"%s","images":"%s"}}' \
  "$(encode "$source")" "$(encode "$images")" | kube create -f - > /dev/null

# The app would remove images that are not in the database yet
kube scale deploy/storage-manager --replicas=0
kube wait --for=delete pod -l app=storage-manager --timeout=120s
sed -e "s|IMAGE\$|$image|" -e "s|ARGS\$|$args|" import.yaml | kube apply -f - > /dev/null

shown=0
while true; do
  state=$(kube get job import -o jsonpath='{.status.succeeded}{.status.failed}')
  lines=$(kube logs job/import 2> /dev/null || true)
  if [ -n "$lines" ]; then
    printf '%s\n' "$lines" | tail -n "+$((shown + 1))"
    shown=$(printf '%s\n' "$lines" | wc -l)
  fi
  [ -n "$state" ] && break
  sleep 5
done
[ "$(kube get job import -o jsonpath='{.status.succeeded}')" = 1 ] || { echo "The copy failed. The database is unchanged." >&2; exit 1; }
