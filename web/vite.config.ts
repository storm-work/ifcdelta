/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The API runs on :5297 (`dotnet run --project src/IfcDelta.Api`). In development the
// dev server proxies /api and /hubs to it, so the browser sees one origin and needs no CORS.
const api = process.env.API_PROXY_TARGET ?? 'http://localhost:5297'

// VITE_API_URL is baked into the production bundle. Fail the build on a bad value instead of shipping a site
// whose every request fails (it happened: two Cloudflare Pages variables pasted into one value).
const apiUrl = process.env.VITE_API_URL
if (apiUrl && !/^https?:\/\/[^\s/]+(\/[^\s]*)?$/.test(apiUrl)) {
  throw new Error(`VITE_API_URL must be a plain http(s) URL such as https://example.onrender.com, got: "${apiUrl}"`)
}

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
