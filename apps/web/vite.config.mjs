import { fileURLToPath } from 'node:url'
import { defineConfig, searchForWorkspaceRoot } from 'vite'
import react from '@vitejs/plugin-react'
import tailwind from '@tailwindcss/vite'

const api = new URL(process.env.TSR_API_ORIGIN ?? 'http://127.0.0.1:5184')
if (!['http:', 'https:'].includes(api.protocol) || !['127.0.0.1', 'localhost', '[::1]'].includes(api.hostname) ||
    api.username || api.password || api.pathname !== '/' || api.search || api.hash) {
  throw new Error('TSR_API_ORIGIN must be a loopback origin, not a production URL.')
}
const port = Number(process.env.TSR_VITE_PORT ?? '5173')
if (!Number.isInteger(port) || port < 1024 || port > 65535) throw new Error('Invalid TSR_VITE_PORT')
const proxy = Object.fromEntries(
  ['/api', '^/broadcast(?:[/?]|$)', '^/desk(?:[/?]|$)', '^/live-client(?:[/?]|$)', '/live-api/', '^/key(?:[/?]|$)', '/relay/', '/observer', '/downloads', '/health','^/Register(?:[/?]|$)','/vendor/tabler','/css','/js','/images'].map(path => [path, { target: api.origin }])
)
export default defineConfig({
  plugins: [react(), tailwind()],
  server: {
    host: '127.0.0.1', port, strictPort: true, proxy,
    fs: { allow: [
      searchForWorkspaceRoot(fileURLToPath(new URL('.', import.meta.url))),
      fileURLToPath(new URL('../api/wwwroot/js/snowfall.js', import.meta.url)),
      fileURLToPath(new URL('../api/wwwroot/images/snow-mountains.webp', import.meta.url)),
    ] },
  },
  preview: { host: '127.0.0.1', port, strictPort: true, proxy }
})
