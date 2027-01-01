# Home lab API

ASP.NET Core API that replaces Supabase and the Azure Functions in `api/` when Storage Manager
moves to the home lab. The live app does not use it yet. The plan is in the "Home lab" milestones.

## Run it locally

Needs the .NET 10 SDK and Docker, and a shell in `server/`.

```bash
docker compose up -d                                     # Postgres 17 on port 5433
dotnet run --project src/StorageManager.Api -- migrate   # create or update the tables
dotnet run --project src/StorageManager.Api              # http://localhost:5080
```

The web app uses this API when it is started or built with `VITE_BACKEND=homelab`, from the top folder:

```bash
VITE_BACKEND=homelab npm run dev                         # http://localhost:5173
```

Signing in there needs client settings for Google or Facebook, see below.

`appsettings.Local.json` in `src/StorageManager.Api/` is ignored by git. Put your own settings there.

## Tests

```bash
dotnet test
```

The tests use the Postgres from `compose.yaml` and create a database of their own, which they remove
afterwards. Set `TEST_DATABASE` to a connection string to use another server.

The browser tests in `e2e/` run the web app and this API together. Stand-ins for Google and Facebook sit
outside the API, so it has no test sign-in of its own:

```bash
VITE_BACKEND=homelab npm run build                       # in the top folder
dotnet build -c Release                                  # in server/
npm ci && npx playwright install chromium && npm test    # in e2e/
```

To run them against the container images, which then start as in the cluster:

```bash
docker compose build && E2E_CONTAINERS=1 npm test        # in e2e/
```

## Settings

| Environment variable | Purpose |
| --- | --- |
| `App__PublicUrl` | The address people open. Sign-in return addresses are built from it. |
| `App__KeysPath` | Folder for the keys that encrypt the session cookie. Must survive a deploy. |
| `App__ImagesPath` | Folder for images |
| `ConnectionStrings__App` | Database connection for the running API. `migrate` creates this login. |
| `ConnectionStrings__Migrations` | Connection as the owner of the database, only for `migrate` |
| `Auth__Google__ClientId`, `Auth__Google__ClientSecret` | Google sign-in. Left out: no Google sign-in. |
| `Auth__Facebook__AppId`, `Auth__Facebook__AppSecret` | The same for Facebook |

`/healthz` answers when the API runs, and `/readyz` when it also reaches the database.

## Sign-in

The API talks to Google and Facebook itself. Register these return addresses there, with the
address from `App__PublicUrl` in front:

- `/api/auth/google/callback`
- `/api/auth/facebook/callback`

A user is found by the provider's own user id, never by email. Two accounts with the same email
stay separate until the signed-in user adds the other one (`POST /api/auth/{provider}/link`).
The session is an encrypted cookie that holds only our own user id.

## Database

SQL files in `src/StorageManager.Api/Data/Migrations/` run in name order, each once. Never change a
file that has been used; add a new one.

Access rules are checked twice: by the API, and by row level security in Postgres. The API's login
owns nothing and sets `app.user_id` in every transaction (`Database.AsUser`). Without it no rows are
visible. What the rules don't allow directly, such as sharing a space, is done by functions in the
`app` schema that check the caller themselves.

## Images

Uploads become a WebP of at most 4096 pixels per side, which is a full 12 megapixel photo, and a thumbnail of 480x360, in a folder named by the image's id
under `App__ImagesPath`. Exif data is removed, because it can tell where a photo was taken. An image
can be seen by those who can see its space or box. Until it is saved on one, only by the uploader.

Images are converted one at a time to limit memory. Once an hour the API removes uploads that haven't
been saved on anything within 24 hours, and files that are missing in the database. If many files are
missing there it deletes nothing and logs an error, since that suggests the wrong database.

Uploads pass through the temp folder, so a container with a read-only file system needs a writable `/tmp`.

## Security

- Every endpoint requires sign-in unless it opts out with `AllowAnonymous`.
- Changing requests from another origin are refused, also from other apps on the same domain.
