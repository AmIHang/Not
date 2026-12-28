# Android app

The sample's client also runs as an Android app: the same client, packed into a [Capacitor](https://capacitorjs.com) shell. This is a prototype: it needs a connection to the server, there is no iOS project, and the templates for new projects do not contain it.

## What the server needs

The pages of the app come from `https://localhost` on the device, not from the server, so the app is another origin and does not get the authentication cookie. Two options of `AddNotSecurity`, both off by default, let it in. The sample's [Program.cs](../../Samples/NotFramework.Sample.Web/Program.cs) sets both.

| Option | What it does |
| --- | --- |
| `TokenLogin` | Users can also sign in with a token. `POST /ui/auth/token` takes a username and password (with `PasswordLogin`) and `POST /ui/auth/refresh` a refresh token. Both answer with an access token and a refresh token. |
| `CorsOrigins` | The origins whose pages may call the server, for example `https://localhost`. Every other origin is refused. |

The tokens are ASP.NET Core's bearer tokens. An access token lasts an hour and a refresh token 14 days; change that with `services.Configure<BearerTokenOptions>(BearerTokenDefaults.AuthenticationScheme, ...)`. Switching the tenant or changing the password with a token answers with new tokens. The web app keeps using the cookie.

- The server does not store tokens, so signing out deletes them on the device only. A copied refresh token works until it expires, the user is deactivated, or the user changes the password. An access token issued before a password change still works until it expires.
- Tokens are protected with the server's data protection keys. If those keys are lost, every user has to sign in again; several servers must share them.

## What the client needs

[app.ts](../../Samples/NotFramework.Sample.Web/ClientApp/src/app.ts) calls `configureApi` with the server's address and the place to keep the refresh token, and handles the back button. The token is encrypted with a key in the Android keystore; the access token is only in memory. Only builds with `--mode app` contain this file. The address is `VITE_NOT_SERVER` in `.env.app` and is fixed when the app is built.

## Run it

Install Node.js 24 or later, JDK 21, and the Android SDK with platform 37. Android Studio (2026.1.4 or later for Capacitor 9) brings the last two. For builds on the command line, `JAVA_HOME` must point to the JDK (Android Studio's is its `jbr` folder) and `ANDROID_HOME` to the SDK. The app runs on Android 8 (API 26) and later. Start the sample server on port 5180 as described in [Getting started](Getting-Started.md), start an emulator or connect a phone with USB debugging, and run the following from `Samples/NotFramework.Sample.Web/ClientApp`.

```sh
npm install
npm run app
adb reverse tcp:5180 tcp:5180
npx cap run android
```

`npm run app` builds the client and copies it into the `android` project; run it again after every change to the client. `adb reverse` lets the device reach the server of this computer as `localhost:5180`. Unencrypted HTTP works in debug builds only; for anything else, set `VITE_NOT_SERVER` to an `https` address.

## Proposal: sign in with Microsoft or Google

This is not built; the app hides the buttons of sign-in providers. Google refuses to sign users in inside an embedded web view, so the app has to use the system browser.

1. The app creates a random secret and opens `/ui/auth/external/<provider>` in the system browser (`@capacitor/browser`), with a hash of the secret.
2. The server signs the user in as it does today. The client secret and the callback `/signin-<name>` stay on the server, so nothing changes at the provider.
3. Instead of setting the cookie, the server creates a code that works once and for a minute, tied to the hash. It redirects to the app's address, which must be configured on the server like the CORS origins.
4. Android opens the app with that address, preferably a verified app link (`https`), because any other app can claim a custom scheme.
5. The app sends the code and the secret to the server and gets the same tokens as with a password. From there on nothing differs.

[Back to the wiki](Home.md)
