import { defineConfig } from "vitest/config";
import path from "path";

export default defineConfig({
    resolve: {
        alias: {
            "@/backend/selected": path.resolve(import.meta.dirname, "./src/backend/supabase"),
            "@": path.resolve(import.meta.dirname, "./src"),
        },
    },
    test: {
        environment: "jsdom",
        setupFiles: [],
        globals: true,
        include: ["src/__tests__/**/*.test.ts", "src/__tests__/**/*.test.tsx"],
        coverage: {
            reporter: ["text", "html"],
        },
    },
});
