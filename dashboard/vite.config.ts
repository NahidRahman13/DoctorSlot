import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';
import { defineConfig } from 'vitest/config';

// During development the .NET app runs next to Vite. The proxy makes both look like one website.
const api = process.env.API_URL ?? 'http://localhost:5215';

export default defineConfig({
  base: '/dashboard/',
  plugins: [react(), tailwindcss()],
  server: { port: 5173, strictPort: true, proxy: { '/api': api } },
  test: { environment: 'jsdom', setupFiles: './src/test/setup.ts', restoreMocks: true },
});
