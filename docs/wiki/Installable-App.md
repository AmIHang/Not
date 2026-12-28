# Installable app

An application can be installed from the browser: it gets an icon on the home screen or in the start menu and opens in a window of its own. It stays the web client the host serves, so it needs a connection and is up to date with every release. An app for the store is something else, see [Android app](Android-App.md).

New applications have this from the template. The files are in the web host's `ClientApp`:

| File | Purpose |
| --- | --- |
| `public/manifest.webmanifest` | The name, the icons, and how the app opens |
| `public/icon-192.png`, `public/icon-512.png` | The icon. Android also crops the large one to the shape of the device (`maskable`) |
| `index.html` | Links the manifest, the browser tab's icon, and the icon for iOS (`apple-touch-icon`), which the sign-in page shows, too |

To make an existing application installable, copy these files and the links from the [application template](../../Templates/Application/__Name__.Web/ClientApp) and replace `__Name__`.

## Install

The host must be reached over https. Only `localhost` works without it.

- **Android (Chrome):** menu → **Add to home screen** or **Install app**.
- **iPhone and iPad (Safari):** share → **Add to Home Screen**.
- **Desktop (Chrome, Edge):** the install button in the address bar.

## Change the icon

In the designer, open the application and choose **Overview → Icon → Change**. It takes any image the browser can read. A square image without transparency is used as it is. Any other goes onto a background colour, small enough that Android does not crop it. The designer writes both sizes under new names, enters them in the manifest and `index.html`, and deletes the icons it replaces. Then build the client and deploy the host.

To do it by hand:

1. Make two square PNG files, 192×192 and 512×512 pixels. Fill the whole square without transparency and keep everything important inside the middle circle with 80% of the width, because Android crops the rest.
2. Give them new names, such as `icon-192-v2.png` and `icon-512-v2.png`, and put them into `public` in place of the old ones.
3. Enter the new names in `public/manifest.webmanifest` and in `index.html`.
4. Build the client and deploy the host.

Before anyone has installed the application, replacing the two files under their old names is enough.

Keep the address of the manifest (`/manifest.webmanifest`) and its `start_url`. Installed apps look for updates there.

### What installed apps do

- **Android (Chrome):** the app notices the changed manifest when it is opened, which can take a day or more. Users can then accept a new icon or name under **Review app update** in the menu. Chrome compares the manifest's icon entries, not the images, so a new image under the old name goes unnoticed. See Chrome's notes on [manifest updates](https://web.dev/articles/manifest-updates) and [reviewing them](https://developer.chrome.com/blog/improvements-to-web-app-updates).
- **iPhone and iPad:** expect the old icon to stay. Apple has announced no fix for the [report about it](https://bugs.webkit.org/show_bug.cgi?id=216197). Users remove the app from the home screen and add it again.
- **Desktop (Chrome, Edge):** do not count on a new icon either. Installing the app again brings it.

[Back to the wiki](Home.md)
