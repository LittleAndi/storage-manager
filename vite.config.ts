import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import path from "path";

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  // VITE_BACKEND=homelab builds the app for the API in server/. Otherwise it uses Supabase.
  const homelab = loadEnv(mode, import.meta.dirname).VITE_BACKEND === "homelab";
  return {
  plugins: [react(), tailwindcss()],
  server: {
    proxy: {
      // The local API in server/, or the local Azure Functions runtime:
      // cd api && func start  (or use: swa start)
      "/api": {
        target: homelab ? "http://localhost:5080" : "http://localhost:7071",
        changeOrigin: true,
      },
    },
  },
  resolve: {
    alias: {
      // Only the chosen one ends up in the build
      "@/backend/selected": path.resolve(
        import.meta.dirname,
        homelab ? "./src/backend/homelab" : "./src/backend/supabase",
      ),
      "@": path.resolve(import.meta.dirname, "./src"),
    },
  },
  build: {
    // Vite 8 builds with Rolldown by default. Rolldown's rollupOptions is an
    // alias kept only for compatibility, and the object form of
    // `output.manualChunks` is no longer supported (Rollup-only). Use
    // Rolldown's native `rolldownOptions.output.codeSplitting.groups` API
    // instead: https://rolldown.rs/in-depth/manual-code-splitting
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            {
              name: "react",
              test: /[\\/]node_modules[\\/](react|react-dom|react-router-dom)[\\/]/,
            },
            {
              name: "forms",
              test: /[\\/]node_modules[\\/](react-hook-form|@hookform[\\/]resolvers|zod)[\\/]/,
            },
            {
              name: "ui",
              test: /[\\/]node_modules[\\/](@radix-ui[\\/]react-alert-dialog|@radix-ui[\\/]react-avatar|@radix-ui[\\/]react-dialog|@radix-ui[\\/]react-icons|@radix-ui[\\/]react-label|@radix-ui[\\/]react-select|@radix-ui[\\/]react-slot|lucide-react)[\\/]/,
            },
            {
              name: "data",
              test: /[\\/]node_modules[\\/](@supabase[\\/]supabase-js|zustand)[\\/]/,
            },
          ],
        },
      },
    },
  },
};
});
