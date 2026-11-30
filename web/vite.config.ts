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
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
  },
})
