# Running on the home lab

The app runs in the MicroK8s cluster in [homelab](https://github.com/LittleAndi/homelab) and is
deployed by Flux ([ADR-0018](https://github.com/LittleAndi/homelab/blob/main/adr/adr-0018-flux-gitops-oci.md),
[ADR-0019](https://github.com/LittleAndi/homelab/blob/main/adr/adr-0019-public-apps-cloudflare-tunnel.md)).
On a merge to `main`, `.github/workflows/images.yml` tests and publishes the images and a signed copy
of `k8s/`. Flux checks the signature and updates the app. Until the switch, Azure still serves the live app.

There are two environments, each with its own database, images, secrets and tunnel:

| | Test | Live |
|---|---|---|
| Namespace | `storage-manager-test` | `storage-manager` |
| Gets a new version | on every merge to `main` | when it is released |
| Nightly copy of the database | no | yes |

**Release.** Try the version in the test environment, then start the workflow `Release` under Actions. It
gives the live environment exactly what the test environment has, or an older version if you name one,
for example `sha-1a2b3c4`. Going back to an older version doesn't undo changes to the tables.

The commands below are for the test environment. For the live one, write `storage-manager` instead of
`storage-manager-test` everywhere, also as the Flux name. The scripts stop if `NAMESPACE` is missing, so
that nothing happens to the live environment by mistake. Labels printed in the test environment lead to
the test address.

| Part | What it does | Where its data is |
|---|---|---|
| `storage-manager` | The web app and the API in one pod | Images and session keys in the volume `files` (ZFS) |
| `postgres` | The database | Volume `postgres`, on the SSD of one node |
| `backup` | Copies the database at 00:15 UTC, keeps 14 days | Volume `backups` (ZFS) |
| `cloudflared` | Makes the app public through Cloudflare Tunnel | |
| `postgres-exporter` | Gives Prometheus statistics about the database | |

A deploy never deletes a volume. This repo is public, so the address, client IDs, passwords and the
tunnel token are only in Secrets in the cluster.

## First time

You need `kubectl` against the cluster.

1. **Namespace.** Add the namespace and its `flux` account in homelab
   (`clusters/homelab/infra/`), with the pod security level `restricted`. The images are public, so
   it needs no token for GHCR.
2. **Tunnel.** Create a tunnel in Cloudflare. Copy only the token from the command it shows. Add a
   published application with the public address and the service URL `http://storage-manager`.
3. **Google and Facebook.** Allow these return addresses in their settings:
   `https://<address>/api/auth/google/callback` and `https://<address>/api/auth/facebook/callback`.
4. **Secrets.** Run `NAMESPACE=storage-manager-test ./create-secrets.sh` and answer the questions. It
   makes up the database passwords itself. To change an answer later, run it again and then
   `kubectl -n storage-manager-test rollout restart deploy`.
5. **Tenant.** Add a file for the environment in `clusters/homelab/tenants/` in homelab, which follows
   `oci://ghcr.io/littleandi/storage-manager-deploy` and trusts signatures from this repo's `images.yml`
   on `refs/heads/main`. Live follows the tag `live`, and test follows `main`.

## Check

```bash
flux -n storage-manager-test get all
kubectl -n storage-manager-test get pods
kubectl -n storage-manager-test create job --from=cronjob/backup backup-manual
kubectl -n storage-manager-test logs -f job/backup-manual
```

## Copy from Supabase and Azure

`import.sh` copies users, spaces, boxes, items, members and images, with the same ids, so that printed
labels keep working. It only reads from Supabase and Azure, and can be run as many times as needed.
The app is stopped meanwhile.

You need the host and user of the session pooler in Supabase (Connect) with the database password, and a
SAS URL for the container with images in Azure, with only Read and List.

```bash
flux -n storage-manager-test suspend kustomization storage-manager-test
NAMESPACE=storage-manager-test ./import.sh              # the first time, when the database is empty
NAMESPACE=storage-manager-test ./import.sh --replace    # later: deletes everything in the home lab database first
flux -n storage-manager-test resume kustomization storage-manager-test
```

It ends with the number of rows on each side and an explanation of each difference. If it fails, the
database is unchanged. Images that were already copied are skipped, so run it once well before the switch.

- Facebook gives each Facebook app its own user ids, so keep the same Facebook app. Otherwise people who
  sign in with Facebook get a new, empty account.
- Images are converted again, which also removes the place where a photo was taken.

## Monitoring

Prometheus in the home lab reads `postgres-exporter`, and Grafana shows it under the dashboards
"Postgres Overview" and "Postgres queries and tables". Alerts are in homelab
(`clusters/homelab/infra/storage-manager-alerts.yaml`). The exporter makes its own login, `monitoring`,
which can read statistics but no data. There is no password to keep.

**`DatabaseCollationMismatch`** means that a new Postgres image sorts text by newer rules than the
indexes were built with, so searches and unique text can go wrong. Rebuild them, with the app stopped
or at a quiet time:

```bash
kubectl -n storage-manager-test exec postgres-0 -- psql -U postgres -d storage_manager \
  -c 'reindex database storage_manager' -c 'alter database storage_manager refresh collation version'
```

## Restore the database

This replaces everything in the database with the copy, and stops the app meanwhile. Make a new copy
first if the database still works. Flux has to be paused, or it starts the app again too early.

```bash
NAMESPACE=storage-manager-test ./restore.sh                                     # lists the copies
flux -n storage-manager-test suspend kustomization storage-manager-test
NAMESPACE=storage-manager-test ./restore.sh storage-manager-20270101-001502.dump
flux -n storage-manager-test resume kustomization storage-manager-test
```

Images are not in the copies. They come back from a ZFS snapshot of the volume `files`. An image that
was added after the copy stays on disk without being shown.

## Test the files

`test/run.sh` starts everything in an empty [kind](https://kind.sigs.k8s.io/) cluster and checks the
security rules, the network rules, a backup and a restore. CI runs it on every pull request that
changes the app.
