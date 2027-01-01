#!/bin/bash
# Creates the Secrets that the files in k8s/ use. Run it once, before the first deploy.
# Nothing you type is shown, saved in the shell history or visible in the list of processes.
set -euo pipefail
: "${NAMESPACE:?Say which environment: NAMESPACE=storage-manager-test (test) or NAMESPACE=storage-manager (live)}"

kube() { kubectl -n "$NAMESPACE" "$@"; }

ask() { # name, question
  local value
  read -rsp "$2: " value
  echo >&2
  printf -v "$1" %s "$value"
}

# Creates or replaces a Secret, from a name followed by keys and values. Keys with an empty value
# are left out. The values go through a pipe, never as arguments to a program.
secret() {
  local name=$1 data="" value
  shift
  while [ $# -gt 0 ]; do
    if [ -n "$2" ]; then
      value=$(printf %s "$2" | base64 | tr -d '\n')
      data+="${data:+,}\"$1\":\"$value\""
    fi
    shift 2
  done
  kube delete secret "$name" --ignore-not-found > /dev/null
  printf '{"apiVersion":"v1","kind":"Secret","metadata":{"name":"%s"},"data":{%s}}' "$name" "$data" |
    kube create -f -
}

# A new password doesn't change the one the database was created with, so never replace this
if kube get secret database > /dev/null 2>&1; then
  echo "The passwords for the database exist and are kept."
else
  secret database owner-password "$(openssl rand -hex 32)" app-password "$(openssl rand -hex 32)"
fi

read -rp "Public address, for example https://storage.example.com: " url
ask google_id "Google client ID"
ask google_secret "Google client secret"
ask facebook_id "Facebook app ID (empty to leave Facebook out)"
ask facebook_secret "Facebook app secret"
secret app public-url "$url" \
  google-client-id "$google_id" google-client-secret "$google_secret" \
  facebook-app-id "$facebook_id" facebook-app-secret "$facebook_secret"

ask tunnel "Token for the Cloudflare tunnel (empty to keep the current one)"
if [ -n "$tunnel" ]; then
  secret cloudflare-tunnel token "$tunnel"
fi
