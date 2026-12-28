import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// @not/ui comes as source from the framework's Client folder; dedupe keeps one React and one Mantine for both.
// The build goes into the host's wwwroot; in development (npm run dev), /ui and the sign-in providers' callbacks
// (/signin-<provider>) are passed on to the running host.
// With --mode app, the build is the one Capacitor packs into the Android app (dist).
export default defineConfig(({ mode }) => ({
  plugins: [react()],
  resolve: { dedupe: ['react', 'react-dom', '@mantine/core', '@mantine/hooks', '@mantine/dates', 'dayjs'] },
  build: { outDir: mode === 'app' ? 'dist' : '../wwwroot', emptyOutDir: true },
  server: { proxy: { '/ui': 'http://localhost:5180', '^/signin-': 'http://localhost:5180' } },
}));
