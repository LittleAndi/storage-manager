# Storage Manager

Storage Manager is a modern, responsive Single Page Application (SPA) for managing storage spaces, boxes, and items. It supports multiple users, sharing, roles (Owner/Editor/Viewer), and invitations. The app is designed to be accessible, keyboard-friendly, and permission-aware.

## Features

- Manage storage spaces, boxes, and items
- User roles: Owner, Editor, Viewer
- Invite collaborators and share access
- QR code creation for labels to boxes
- Image upload & management for spaces and boxes (with lazy loading & caching)
- Bulk operations: move, delete, export, tag
- Accessible UI (WCAG AA)
- Mobile-first design

## Tech Stack

**Frontend**
- React 19 + TypeScript 5.9
- Vite 7
- Tailwind CSS v4 (via `@tailwindcss/vite`) + shadcn/ui + Radix UI primitives
- Zustand (state management)
- React Router v7
- React Hook Form + Zod (schema validation)
- Sonner (toast notifications)
- Lucide React Icons

**Backend / API**
- ASP.NET Core (.NET 10) in `server/`, with Google and Facebook sign-in of its own
- PostgreSQL 17, with row level security
- Images as files on disk

**Tooling & Dev Experience**
- Node.js ^22.22.2, ^24 or ≥ 26 (jsdom 31 asks for 24.15 or later on Node 24)
- TypeScript project refs (`tsconfig.app.json`, `tsconfig.node.json`)
- ESLint 10 + `typescript-eslint` + React Hooks/Refresh plugins
- Vitest + React Testing Library + User Event (unit/integration)
- Playwright (E2E, optional)
- GitHub Actions, container images and Flux (deploy to the home lab)

**Other**
- Vite chunk splitting (manualChunks in `vite.config.ts`) for perf

## Main Pages & Routes

- `/` — Dashboard (stats, recent activity, quick access)
- `/spaces` — List of storage spaces
- `/spaces/new` — Create storage space wizard
- `/spaces/:spaceId` — Storage space detail
- `/spaces/:spaceId/boxes/new` — Create box
- `/spaces/:spaceId/boxes/:boxId` — Box detail
- `/spaces/:spaceId/boxes/:boxId/items/new` — Add item
- `/items/:itemId` — Item detail
- `/profile` — User profile, invites, connected accounts
- `/auth/*` — Login / register / forgot password / accept invite

## Accessibility & Testing

- All interactive elements are keyboard-focusable and have proper aria-labels
- Color contrast meets WCAG AA
- Images have descriptive alt text when meaningful; decorative placeholders use empty or generic alt
- Unit, integration, and E2E tests for major flows and role-based UI

## Acceptance Criteria

- Users can create a space, invite another user, and see shared spaces
- Editors can create and move items; Viewers have read-only access
- QR code scanning opens correct link to box and respects permissions
- All pages work on desktop and mobile widths

## Run it locally

Needs Node, the .NET 10 SDK and Docker. Start the database and the API as described in
[server/README.md](server/README.md), and then the web app:

```bash
npm install
npm run dev     # http://localhost:5173
```

The web app needs no settings of its own. It sends everything under `/api` to the API on port 5080.

## Images

A space or box can have several images, and `image_ids` holds their ids in order. The first one is the
main image. The API stores each image as an original and a thumbnail, and only shows it to those who can see
the space or box. It removes images that are no longer used by itself. See "Images" in
[server/README.md](server/README.md).

In the web app, `src/lib/imageUrls.ts` finds the addresses and remembers them during the session.

## Hosting

The app runs in containers on a home lab cluster, with a test environment and a live one. A merge to `main`
goes to test, and the workflow `Release` moves a tested version to live. See [deploy/README.md](deploy/README.md).

---

## Testing Strategy (Images)

- Unit tests cover upload helper, URL resolution caching, in‑flight dedupe, and missing URL behavior.
- Browser tests in `e2e/` upload real files and check who can see them.
- Separate tests verify clearing images sends `image_id: null`.

Run all tests:

```bash
npm test
```

---

## Future Enhancements

- Alt text customization per image
- Drag & drop multi-image support
- Progressive image preview (blur-up)
