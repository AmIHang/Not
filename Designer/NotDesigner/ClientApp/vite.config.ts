import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The build goes into the designer's wwwroot; in development (npm run dev), /api goes to the running designer. Single
// controls come as source from the framework's client (../../../Client): dedupe keeps one React and one Mantine for both.
export default defineConfig({
  plugins: [react()],
  resolve: { dedupe: ['react', 'react-dom', '@mantine/core', '@mantine/hooks'] },
  build: { outDir: '../wwwroot', emptyOutDir: true },
  server: { fs: { allow: ['.', '../../../Client'] }, proxy: { '/api': 'http://localhost:5190' } },
});
