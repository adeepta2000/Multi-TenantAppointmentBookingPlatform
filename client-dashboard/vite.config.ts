import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { tanstackRouter } from '@tanstack/router-plugin/vite'
import { fileURLToPath } from 'node:url'

// The dashboard is a static SPA (see README.md for why it is not Next.js).
// In development /api is proxied to the ASP.NET Core API, so the browser sees one origin: the
// httpOnly refresh cookie (SameSite=Strict, Path=/api/auth) works with no CORS configuration.
export default defineConfig({
  plugins: [
    // File-based routes in src/routes. autoCodeSplitting lazy-loads every route's component, so each
    // feature (onboarding, calendar, customers...) is its own chunk, fetched on first visit.
    tanstackRouter({ target: 'react', autoCodeSplitting: true }),
    react(),
    tailwindcss(),
  ],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: process.env.SLOTLY_API_URL ?? 'http://localhost:5087',
        // The API classifies hosts: "localhost" is a platform host, where signup and sign-in are served.
        changeOrigin: true,
      },
    },
  },
  test: {
    environment: 'jsdom',
  },
})
