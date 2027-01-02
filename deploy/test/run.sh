#!/bin/bash
# Starts everything in k8s/ in an empty test cluster, and checks the security rules, the network
# rules, the backup and the restore. Needs kind, and the images storage-manager-{api,web}:test.
set -euo pipefail
export NAMESPACE=storage-manager
cd "$(dirname "$0")"

cluster=storage-manager-test
export KUBECONFIG; KUBECONFIG=$(mktemp)
kube() { kubectl -n storage-manager "$@"; }
fail() { echo "FAILED: $*" >&2; exit 1; }
finish() {
  status=$?
  if [ $status != 0 ]; then
    kube get pods,jobs,pvc || true
    kube get events --sort-by=.lastTimestamp | tail -40 || true
    kube logs deploy/storage-manager --all-containers --tail=40 || true
    kube logs postgres-0 --tail=40 || true
  fi
  kind delete cluster --name $cluster
  rm -f "$KUBECONFIG"
  exit $status
}
trap finish EXIT

kind create cluster --name $cluster --wait 120s
kind load docker-image --name $cluster storage-manager-api:test storage-manager-web:test

# The same rules as the namespace in the home lab
kubectl create namespace storage-manager
kubectl label namespace storage-manager pod-security.kubernetes.io/enforce=restricted

printf '%s\n' https://storage.example.com google-id google-secret facebook-id facebook-secret "" |
  ../create-secrets.sh

# A pod that breaks the security rules gives a warning here, and never starts
kubectl apply -k . 2>&1 | tee /tmp/apply.log
if grep -qi warning /tmp/apply.log; then fail "the files give warnings"; fi
kube rollout status statefulset/postgres --timeout=240s
kube rollout status deploy/storage-manager --timeout=240s
kube rollout status deploy/postgres-exporter --timeout=120s

sql() { kube exec postgres-0 -- psql -U postgres -d storage_manager -tAc "$1"; }

# Runs a command in a pod with a label, as a stand-in for another program in the namespace
as() {
  local label=$1 name="check-$RANDOM" result=0
  shift
  kube run "$name" --image=storage-manager-web:test --labels="app=$label" --restart=Never \
    --overrides='{"spec": {"securityContext": {"runAsNonRoot": true, "runAsUser": 101,
      "seccompProfile": {"type": "RuntimeDefault"}}}}' \
    --override-type=strategic --dry-run=client -o json --command -- "$@" |
    kubectl patch --local -f - --type=json -o json -p '[{"op": "add",
      "path": "/spec/containers/0/securityContext",
      "value": {"allowPrivilegeEscalation": false, "capabilities": {"drop": ["ALL"]}}}]' |
    kube create -f - > /dev/null
  kube wait --for=jsonpath='{.status.phase}'=Succeeded "pod/$name" --timeout=40s > /dev/null 2>&1 || result=1
  kube logs "$name"
  kube delete pod "$name" --now > /dev/null
  return $result
}
app=(wget -qO- -T 5 http://storage-manager/api/auth/providers)
database=(nc -z -w 5 postgres 5432)

echo "The tunnel reaches the app, and the app knows both sign-in providers"
providers=$(as cloudflared "${app[@]}") || fail "the tunnel can't reach the app"
echo "$providers"
[[ "$providers" == *google*facebook* ]] || fail "a sign-in provider is missing"
echo "The backup reaches the database"
as backup "${database[@]}" || fail "the backup can't reach the database"
echo "Nothing else gets through"
if as other "${app[@]}"; then fail "any pod can reach the app"; fi
if as other "${database[@]}"; then fail "any pod can reach the database"; fi
if as cloudflared "${database[@]}"; then fail "the tunnel can reach the database"; fi

echo "Only Prometheus reads the statistics, and they hold no passwords"
# Runs as a pod with the same labels as Prometheus in the home lab
metrics() {
  local result=0 url
  url="http://$(kube get pod -l app=postgres-exporter -o jsonpath='{.items[0].status.podIP}'):9187/metrics"
  kubectl -n monitoring run prometheus --image=storage-manager-web:test --restart=Never \
    --labels="app.kubernetes.io/name=$1" --command -- wget -qO- -T 10 "$url" > /dev/null
  kubectl -n monitoring wait --for=jsonpath='{.status.phase}'=Succeeded pod/prometheus \
    --timeout=40s > /dev/null 2>&1 || result=1
  kubectl -n monitoring logs prometheus
  kubectl -n monitoring delete pod prometheus --now > /dev/null
  return $result
}
kubectl create namespace monitoring
# The service account of a new namespace takes a moment
for _ in $(seq 30); do kubectl -n monitoring get serviceaccount default > /dev/null 2>&1 && break; sleep 1; done
check_metrics() {
  metrics prometheus > /tmp/metrics || fail "Prometheus can't read the statistics"
  for line in "pg_up 1" "storage_manager_collation_mismatch{.*} 0" \
    "pg_stat_statements_query_id{.*spaces.*} 1" 'pg_scrape_collector_success{collector="stat_statements"} 1'; do
    grep -q "^$line" /tmp/metrics || { grep "^pg_up\|collector_success\|collation" /tmp/metrics; fail "missing: $line"; }
  done
  if grep '^pg_stat_statements_query_id' /tmp/metrics | grep -i "password"; then fail "a query shows a password"; fi
  if grep '^pg_scrape_collector_success.* 0$' /tmp/metrics; then fail "a collector doesn't work"; fi
}
sql "select count(*) from spaces" > /dev/null
check_metrics
if metrics other > /dev/null; then fail "any pod can read the statistics"; fi

echo "A copy of the database can be restored"
sql "create table restore_test as select 'before' as value" > /dev/null
kube create job backup-test --from=cronjob/backup > /dev/null
kube wait --for=condition=Complete job/backup-test --timeout=120s
kube logs job/backup-test
file=$(kube logs job/backup-test | grep -oE 'storage-manager-[0-9-]+\.dump' | head -1)
policies="select count(*) from pg_policies"
before=$(sql "$policies")
sql "update restore_test set value = 'after'" > /dev/null
../restore.sh
../restore.sh "$file"
[ "$(sql "select value from restore_test")" = before ] || fail "the old data didn't come back"
[ "$(sql "$policies")" = "$before" ] || fail "the access rules didn't come back"
as cloudflared "${app[@]}" > /dev/null || fail "the app doesn't work after the restore"
kube rollout status deploy/postgres-exporter --timeout=120s
sql "select count(*) from spaces" > /dev/null
check_metrics

echo "The copy from Supabase starts, and stops without changes when Supabase can't be reached"
if printf '%s\n' supabase.invalid postgres.test 'p"w;d' 'https://azure.invalid/images?sig=x' | ../import.sh --replace > /tmp/import.log 2>&1; then
  fail "the copy should have failed"
fi
cat /tmp/import.log
grep -q "supabase.invalid\|Name or service not known" /tmp/import.log || fail "the copy didn't get as far as Supabase"
if grep -qi "warning\|sig=x" /tmp/import.log; then fail "the copy gives a warning or shows a key"; fi
if kube get secret import > /dev/null 2>&1; then fail "the keys for the copy are left behind"; fi
kube rollout status deploy/storage-manager --timeout=120s
[ "$(sql "select value from restore_test")" = before ] || fail "the copy changed the database"

echo "All checks passed"
