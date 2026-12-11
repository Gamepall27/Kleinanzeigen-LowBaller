import { resolve } from 'node:path';
import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

/**
 * Content scripts cannot be ES modules, so they are bundled into one IIFE file.
 * The Tailwind CSS is imported with ?inline and injected into a Shadow DOM, so the
 * extension never leaks styles into Kleinanzeigen and vice versa.
 */
export default defineConfig(({ mode }) => ({
  plugins: [react(), tailwindcss()],
  publicDir: false,
  define: {
    'process.env.NODE_ENV': JSON.stringify(mode === 'development' ? 'development' : 'production'),
  },
  build: {
    outDir: 'dist',
    emptyOutDir: false,
    sourcemap: mode === 'development' ? 'inline' : false,
    target: 'chrome120',
    lib: {
      entry: resolve(import.meta.dirname, 'src/content/index.tsx'),
      name: 'LowBallerContent',
      formats: ['iife'],
      fileName: () => 'content.js',
    },
  },
}));
