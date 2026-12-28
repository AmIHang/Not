import { App } from '@capacitor/app';
import { SecureStorage } from '@aparajita/capacitor-secure-storage';
import { configureApi } from '@not/ui';

// What the Android app needs and the web app does not: the server's address, the sign-in kept in the Android keystore,
// and the back button.
const key = 'refreshToken';

configureApi({
  server: import.meta.env.VITE_NOT_SERVER,
  tokens: {
    get: async () => (await SecureStorage.get(key)) as string | null,
    set: async token => { await (token ? SecureStorage.set(key, token) : SecureStorage.remove(key)); },
  },
});

App.addListener('backButton', ({ canGoBack }) => (canGoBack ? window.history.back() : App.minimizeApp()));
