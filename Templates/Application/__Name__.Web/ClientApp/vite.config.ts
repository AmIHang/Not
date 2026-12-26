import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// @not/ui comes as source from the framework; dedupe keeps one React and one Mantine for both. The build goes into
// the host's wwwroot; in development (npm run dev), /ui and the sign-in providers' callbacks go to the running host.
export default defineConfig({
  plugins: [react()],
  resolve: { dedupe: ['react', 'react-dom', '@mantine/core', '@mantine/hooks', '@mantine/dates', 'dayjs'], preserveSymlinks: true },
  build: { outDir: '../wwwroot', emptyOutDir: true },
  server: { proxy: { '/ui': 'http://localhost:__Port__', '^/signin-': 'http://localhost:__Port__' } },
});
