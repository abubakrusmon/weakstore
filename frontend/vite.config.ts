import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  resolve: { alias: { '@': '/src' } },
  server: { port: 5173, proxy: { '/api': { target: 'http://localhost:5080', changeOrigin: true }, '/hubs': { target: 'http://localhost:5080', changeOrigin: true, ws: true } } },
  test: { environment: 'jsdom', globals: true, testTimeout: 20_000, setupFiles: ['./src/test-setup.ts'], css: false },
})
