#!/bin/bash
# Creates the Secrets that the files in k8s/ use. Run it once, before the first deploy.
# Nothing you type is shown, saved in the shell history or visible in the list of processes.
set -euo pipefail

kube() { kubectl -n "${NAMESPACE:-storage-manager}" "$@"; }

ask() { # name, question
  local value
  read -rsp "$2: " value
  echo >&2
  printf -v "$1" %s "$value"
}

# A new password doesn't change the one the database was created with, so never replace this
if kube get secret database > /dev/null 2>&1; then
  echo "The passwords for the database exist and are kept."
else
  kube create secret generic database \
    --from-file=owner-password=<(openssl rand -hex 32 | tr -d '\n') \
    --from-file=app-password=<(openssl rand -hex 32 | tr -d '\n')
fi

read -rp "Public address, for example https://storage.example.com: " url
ask google_id "Google client ID"
ask google_secret "Google client secret"
ask facebook_id "Facebook app ID (empty to leave Facebook out)"
ask facebook_secret "Facebook app secret"

files=(--from-file=public-url=<(printf %s "$url"))
if [ -n "$google_id" ]; then
  files+=(--from-file=google-client-id=<(printf %s "$google_id")
    --from-file=google-client-secret=<(printf %s "$google_secret"))
fi
if [ -n "$facebook_id" ]; then
  files+=(--from-file=facebook-app-id=<(printf %s "$facebook_id")
    --from-file=facebook-app-secret=<(printf %s "$facebook_secret"))
fi
kube delete secret app --ignore-not-found > /dev/null
kube create secret generic app "${files[@]}"

ask tunnel "Token for the Cloudflare tunnel (empty to keep the current one)"
if [ -n "$tunnel" ]; then
  kube delete secret cloudflare-tunnel --ignore-not-found > /dev/null
  kube create secret generic cloudflare-tunnel --from-file=token=<(printf %s "$tunnel")
fi
