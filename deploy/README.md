# Running on the home lab

The app runs in the MicroK8s cluster in [homelab](https://github.com/LittleAndi/homelab) and is
deployed by Flux ([ADR-0018](https://github.com/LittleAndi/homelab/blob/main/adr/adr-0018-flux-gitops-oci.md),
[ADR-0019](https://github.com/LittleAndi/homelab/blob/main/adr/adr-0019-public-apps-cloudflare-tunnel.md)).
On a merge to `main`, `.github/workflows/images.yml` tests and publishes the images and a signed copy
of `k8s/`. Flux checks the signature and updates the app. Until the switch, Azure still serves the live app.

| Part | What it does | Where its data is |
|---|---|---|
| `storage-manager` | The web app and the API in one pod | Images and session keys in the volume `files` (ZFS) |
| `postgres` | The database | Volume `postgres`, on the SSD of one node |
| `backup` | Copies the database at 00:15 UTC, keeps 14 days | Volume `backups` (ZFS) |
| `cloudflared` | Makes the app public through Cloudflare Tunnel | |

A deploy never deletes a volume. This repo is public, so the address, client IDs, passwords and the
tunnel token are only in Secrets in the cluster.

## First time

You need `kubectl` against the cluster.

1. **Namespace.** Add the namespace `storage-manager` and its `flux` account in homelab
   (`clusters/homelab/infra/`), with the pod security level `restricted`. The images are public, so
   it needs no token for GHCR.
2. **Tunnel.** Create a tunnel in Cloudflare. Copy only the token from the command it shows. Add a
   published application with the public address and the service URL `http://storage-manager`.
3. **Google and Facebook.** Allow these return addresses in their settings:
   `https://<address>/api/auth/google/callback` and `https://<address>/api/auth/facebook/callback`.
4. **Secrets.** Run `./create-secrets.sh` and answer the questions. It makes up the database
   passwords itself. To change an answer later, run it again and then
   `kubectl -n storage-manager rollout restart deploy`.
5. **Tenant.** Add `clusters/homelab/tenants/storage-manager.yaml` in homelab, which follows
   `oci://ghcr.io/littleandi/storage-manager-deploy:main` and trusts signatures from this repo's
   `images.yml` on `refs/heads/main`.

## Check

```bash
flux -n storage-manager get all
kubectl -n storage-manager get pods
kubectl -n storage-manager create job --from=cronjob/backup backup-manual
kubectl -n storage-manager logs -f job/backup-manual
```

## Restore the database

This replaces everything in the database with the copy, and stops the app meanwhile. Make a new copy
first if the database still works. Flux has to be paused, or it starts the app again too early.

```bash
./restore.sh                                     # lists the copies
flux -n storage-manager suspend kustomization storage-manager
./restore.sh storage-manager-20270101-001502.dump
flux -n storage-manager resume kustomization storage-manager
```

Images are not in the copies. They come back from a ZFS snapshot of the volume `files`. An image that
was added after the copy stays on disk without being shown.

## Test the files

`test/run.sh` starts everything in an empty [kind](https://kind.sigs.k8s.io/) cluster and checks the
security rules, the network rules, a backup and a restore. CI runs it on every pull request that
changes the app.
