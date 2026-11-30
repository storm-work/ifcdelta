/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The API runs on :5297 (`dotnet run --project src/IfcDelta.Api`). In development the
// dev server proxies /api and /hubs to it, so the browser sees one origin and needs no CORS.
const api = process.env.API_PROXY_TARGET ?? 'http://localhost:5297'

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: api, changeOrigin: true },
      '/hubs': { target: api, changeOrigin: true, ws: true },
    },
  },
  build: {
    // The 3D viewer chunk (three.js + web-ifc) is ~4 MB (~550 kB gzipped). It is lazy-loaded on the
    // diff page only, so the main bundle stays small.
    chunkSizeWarningLimit: 4500,
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
})
