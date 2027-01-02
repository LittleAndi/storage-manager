# Developer Guide

## Table of Contents

1. [Backend](#1-backend)
2. [React + TypeScript + Vite](#react--typescript--vite)
3. [ESLint Configuration](#eslint-configuration)
4. [Image Handling Architecture](#image-handling-architecture)
5. [Testing Strategy](#testing-strategy)

---

## 1. Backend

The API in `server/` handles sign-in with Google and Facebook, the database and the images. How to start it,
its settings and its tests are in [server/README.md](server/README.md).

---

## 2. React + TypeScript + Vite

This template provides a minimal setup to get React working in Vite with HMR and some ESLint rules.

### Local development

Vite sends `/api/*` to the API on port 5080. Start both, in separate terminals:

```bash
# Terminal 1, in server/
docker compose up -d
dotnet run --project src/StorageManager.Api -- migrate
dotnet run --project src/StorageManager.Api

# Terminal 2, in the top folder
npm run dev
```

Currently, two official plugins are available:

- [@vitejs/plugin-react](https://github.com/vitejs/vite-plugin-react/blob/main/packages/plugin-react) uses [Babel](https://babeljs.io/) for Fast Refresh
- [@vitejs/plugin-react-swc](https://github.com/vitejs/vite-plugin-react/blob/main/packages/plugin-react-swc) uses [SWC](https://swc.rs/) for Fast Refresh

---

## 3. ESLint Configuration

If you are developing a production application, we recommend updating the configuration to enable type-aware lint rules:

```js
export default tseslint.config([
  globalIgnores(["dist"]),
  {
    files: ["**/*.{ts,tsx}"],
    extends: [
      // Other configs...

      // Remove tseslint.configs.recommended and replace with this
      ...tseslint.configs.recommendedTypeChecked,
      // Alternatively, use this for stricter rules
      ...tseslint.configs.strictTypeChecked,
      // Optionally, add this for stylistic rules
      ...tseslint.configs.stylisticTypeChecked,

      // Other configs...
    ],
    languageOptions: {
      parserOptions: {
        project: ["./tsconfig.node.json", "./tsconfig.app.json"],
        tsconfigRootDir: import.meta.dirname,
      },
      // other options...
    },
  },
]);
```

---

## 4. Image Handling Architecture

The application provides a unified image pipeline for Spaces and Boxes using an `image_id` field stored in the database instead of embedding direct URLs.

### Flow Summary

1. User selects file -> `backend.images.upload` sends `POST /api/images` (multipart) -> returns the id and the address of the thumbnail.
2. The image belongs to the space or box from the moment that is saved with the id in `image_ids`. Uploads that are never saved are removed by the API.
3. Display components call `resolveImageUrl(imageId)` which gets the addresses through `backend.images.urls` and caches them.
4. Lazy loading is driven by `IntersectionObserver` in `BoxCard` and `SpaceCard` to avoid upfront resolution of offscreen images.

### Key Files

- `src/backend/` – everything the app needs from a server, behind one interface (`types.ts`). Components and stores import only `@/backend`. The calls to the API are in `src/backend/homelab/`.
- `src/lib/imageUrls.ts` – higher-level single-id + batch cache, in‑flight promise coalescing, prefetch helper.
- `src/components/forms/ImageUploadField.tsx` – reusable upload/preview/clear UI component.
- `src/hooks/useEntityUpdate.ts` – normalizes `image_id: null` to `undefined` in local state after clearing.

### Clearing Images

Setting the form field to empty triggers a patch with `image_id: null`. The hook ensures local entity objects drop the field so UI reverts cleanly.

### Caching Model

| Layer                          | Purpose                                        | Scope                |
| ------------------------------ | ---------------------------------------------- | -------------------- |
| In-memory map (`imageUrls.ts`) | Fast repeat access                             | Session              |
| In-flight map                  | Prevent duplicate network calls for same id(s) | Request window       |
| Zustand store `imageUrls` maps | Rehydrate between navigations (lightweight)    | Session/localStorage |

### Error / Edge Handling

- Batch resolver returning `null` -> id omitted from final map.
- Upload failure -> user sees inline error; no state mutation occurs.

---

## 5. Testing Strategy

Image logic is tested at multiple layers:

- Unit: `homelabBackend.test.ts` & `imageUrls.test.ts` validate the calls to the API, caching, dedupe, and error fallbacks.
- Browser: `e2e/` tests uploads and access to images against the real API.
- Integration: `imageClear.test.tsx` ensures nulling an image propagates correctly.

When extending the image system (e.g., adding drag & drop or alt text editing), prefer adding a new focused test file alongside existing ones.

You can also install [eslint-plugin-react-x](https://github.com/Rel1cx/eslint-react/tree/main/packages/plugins/eslint-plugin-react-x) and [eslint-plugin-react-dom](https://github.com/Rel1cx/eslint-react/tree/main/packages/plugins/eslint-plugin-react-dom) for React-specific lint rules:

```js
// eslint.config.js
import reactX from "eslint-plugin-react-x";
import reactDom from "eslint-plugin-react-dom";

export default tseslint.config([
  globalIgnores(["dist"]),
  {
    files: ["**/*.{ts,tsx}"],
    extends: [
      // Other configs...
      // Enable lint rules for React
      reactX.configs["recommended-typescript"],
      // Enable lint rules for React DOM
      reactDom.configs.recommended,
    ],
    languageOptions: {
      parserOptions: {
        project: ["./tsconfig.node.json", "./tsconfig.app.json"],
        tsconfigRootDir: import.meta.dirname,
      },
      // other options...
    },
  },
]);
```
