import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";

export default defineConfig({
  plugins: [react()],
  server: {
    // The embedded server owns the API; the dev server proxies to it so the
    // browser only ever talks to one origin (which keeps the session cookie
    // same-site).
    proxy: {
      "/api": {
        target: "http://127.0.0.1:5180",
        changeOrigin: false,
        secure: false,
      },
    },
  },
  build: {
    outDir: "dist",
    // Source maps are not needed by the embedded host and would ship the whole
    // source tree to any browser that asks for them.
    sourcemap: false,
  },
  test: {
    environment: "jsdom",
    setupFiles: ["./src/test/setup.ts"],
    restoreMocks: true,
    coverage: {
      provider: "v8",
      reporter: ["text", "html"],
      include: ["src/**/*.{ts,tsx}"],
      exclude: ["src/test/**", "src/main.tsx", "src/vite-env.d.ts"],
    },
  },
});
