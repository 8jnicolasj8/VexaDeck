import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// Studio is served by the Core from /studio/ at http://127.0.0.1:47802.
// The dev server proxies the admin API, icons and media to a running Core.
export default defineConfig({
  base: '/studio/',
  plugins: [react()],
  server: {
    port: 5174,
    strictPort: false,
    proxy: {
      '/api': 'http://127.0.0.1:47802',
      '/icons': 'http://127.0.0.1:47802',
      '/media': 'http://127.0.0.1:47802',
    },
  },
  build: {
    outDir: '../server/src/VexaDeck.Server/wwwroot/studio',
    emptyOutDir: true,
    target: 'es2020',
    sourcemap: false,
  },
});
