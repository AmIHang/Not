import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The build goes into the designer's wwwroot; in development (npm run dev), /api goes to the running designer.
export default defineConfig({
  plugins: [react()],
  build: { outDir: '../wwwroot', emptyOutDir: true },
  server: { proxy: { '/api': 'http://localhost:5190' } },
});
