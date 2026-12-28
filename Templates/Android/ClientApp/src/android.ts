import { App } from '@capacitor/app';
import { Browser } from '@capacitor/browser';
import { SecureStorage } from '@aparajita/capacitor-secure-storage';
import { configureApi } from '@not/ui';

// What the Android app needs and the web app does not: the server's address, the sign-in kept in the Android keystore,
// signing in with a provider in the system's browser, and the back button.
const key = 'refreshToken';

// shortcut: a sign-in is lost if Android ends the app while the browser is open, keep its secret in the keystore then.
let opened: ((url: string) => void) | undefined;
App.addListener('appUrlOpen', ({ url }) => opened?.(url));

configureApi({
  server: import.meta.env.VITE_NOT_SERVER,
  tokens: {
    get: async () => (await SecureStorage.get(key)) as string | null,
    set: async token => { await (token ? SecureStorage.set(key, token) : SecureStorage.remove(key)); },
  },
  browser: {
    returnUrl: '__AppId__://signin',   // also in AndroidManifest.xml and the server's AppReturnUrls (appsettings.json)
    open: url => new Promise((resolve, reject) => {
      opened = resolve;
      Browser.open({ url }).catch(reject);
    }),
  },
});

App.addListener('backButton', ({ canGoBack }) => (canGoBack ? window.history.back() : App.minimizeApp()));
