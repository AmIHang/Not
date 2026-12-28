# Android app

The client of an application can also run as an Android app: the same client, packed into a [Capacitor](https://capacitorjs.com) shell. The app needs a connection to the server, and there is no iOS project. For an icon on the home screen alone, the [installable web app](Installable-App.md) is enough.

## Add it to a project

The designer asks for it when you create an application (**Set up an Android app**). For an existing one, use **Overview → Android app → Add**. Either way you choose the app ID, by which Android and the store know the app, for example `com.acme.shop`. It cannot change once the app is published.

The designer copies [Templates/Android](../../Templates/Android) into the web project:

| Place | What it gets |
| --- | --- |
| `ClientApp/android` | The Android project, with the application's icon |
| `ClientApp/capacitor.config.ts` | The app's ID and name |
| `ClientApp/.env.app` | The address of the server |
| `ClientApp/src/android.ts`, loaded in `main.tsx` | [What the client needs](#what-the-client-needs) |
| `ClientApp/package.json` | Capacitor's packages and the `app` script |
| `appsettings.json` | [What the server needs](#what-the-server-needs), under `Not:Security` |

Then run `npm install` and `npm run app` in `ClientApp`, and go on as under [Run it](#run-it). Before you give the app to others, set `VITE_NOT_SERVER` in `.env.app` to the server's `https` address.

The project's framework version must have the template. `appsettings.json` and `package.json` must not contain comments, because writing them would lose those.

**Remove** on the same card takes all of this out again and deletes `ClientApp/android` with everything in it, including your own changes. It refuses while a signing key (`.jks`, `.keystore`, `.p12`) is in the folder: without its key, a published app can never be updated. Installed apps can no longer sign in once the server is deployed without the settings.

**Overview → Icon → Change** changes the icon of the Android app, too. Run `npm run app` and build the app again afterwards.

The sections below describe the sample, which was made by hand and differs in names: `app.ts` instead of `android.ts`, and the server's options in `Program.cs` instead of `appsettings.json`.

## What the server needs

The pages of the app come from `https://localhost` on the device, not from the server, so the app is another origin and does not get the authentication cookie. Three options of `AddNotSecurity`, all off by default, let it in. The sample's [Program.cs](../../Samples/NotFramework.Sample.Web/Program.cs) sets all three.

| Option | What it does |
| --- | --- |
| `TokenLogin` | Users can also sign in with a token. `POST /ui/auth/token` takes a username and password (with `PasswordLogin`) and `POST /ui/auth/refresh` a refresh token. Both answer with an access token and a refresh token. |
| `CorsOrigins` | The origins whose pages may call the server, for example `https://localhost`. Every other origin is refused. |
| `AppReturnUrls` | The addresses of apps that a [sign-in with a provider](#sign-in-with-a-provider) may go back to. Needs `TokenLogin`. |

The tokens are ASP.NET Core's bearer tokens. An access token lasts an hour and a refresh token 14 days; change that with `services.Configure<BearerTokenOptions>(BearerTokenDefaults.AuthenticationScheme, ...)`. Switching the tenant or changing the password with a token answers with new tokens. The web app keeps using the cookie.

- The server does not store tokens, so signing out deletes them on the device only. A copied refresh token works until it expires, the user is deactivated, or the user changes the password. An access token issued before a password change still works until it expires.
- Tokens are protected with the server's data protection keys. If those keys are lost, every user has to sign in again; several servers must share them.

## What the client needs

[app.ts](../../Samples/NotFramework.Sample.Web/ClientApp/src/app.ts) calls `configureApi` with the server's address and the place to keep the refresh token, opens the system browser for sign-in providers, and handles the back button. The token is encrypted with a key in the Android keystore; the access token is only in memory. Only builds with `--mode app` contain this file. The address is `VITE_NOT_SERVER` in `.env.app` and is fixed when the app is built.

## Run it

Install Node.js 24 or later, JDK 21, and the Android SDK with platform 37. Android Studio (2026.1.4 or later for Capacitor 9) brings the last two. For builds on the command line, `JAVA_HOME` must point to the JDK (Android Studio's is its `jbr` folder) and `ANDROID_HOME` to the SDK. The app runs on Android 8 (API 26) and later. Start the sample server on port 5180 as described in [Getting started](Getting-Started.md), start an emulator or connect a phone with USB debugging, and run the following from `Samples/NotFramework.Sample.Web/ClientApp`.

```sh
npm install
npm run app
adb reverse tcp:5180 tcp:5180
npx cap run android
```

`npm run app` builds the client and copies it into the `android` project; run it again after every change to the client. `adb reverse` lets the device reach the server of this computer as `localhost:5180`. Unencrypted HTTP works in debug builds only; for anything else, set `VITE_NOT_SERVER` to an `https` address.

## Sign in with a provider

The app also shows the buttons of the server's sign-in providers (Keycloak, Microsoft, Google, GitHub). Google refuses to sign users in inside an embedded web view, so the app uses the system browser.

1. The app creates a random secret and opens `/ui/auth/external/<provider>` in the system browser (`@capacitor/browser`), with the SHA-256 hash of the secret (`challenge`) and its own address (`returnUrl`).
2. The server signs the user in as it does for the web app. The client secret and the callback `/signin-<name>` stay on the server, so nothing changes at the provider.
3. Instead of setting the cookie, the server creates a code that is tied to the hash, and redirects to the app's address with it. If there is no active user for the sign-in, it adds `signInFailed` instead.
4. Android opens the app with that address, and the app sends the code and the secret to `POST /ui/auth/external/token`. It gets the same tokens as with a password.

A code lasts a minute and works once; a wrong secret uses it up. The server keeps the codes in memory, so several servers need sticky sessions that cover both the browser and the app, or a shared store in place of `SignInCodes`.

Signing out of the app does not sign out of the provider in the browser, so the next sign-in may go through without asking.

### The app's address

The server goes back only to the addresses in `AppReturnUrls`, each compared as a whole; any other is refused with status 400. The address is in three places, which must agree: `AppReturnUrls` in `Program.cs`, `returnUrl` in `app.ts`, and the intent filter in [AndroidManifest.xml](../../Samples/NotFramework.Sample.Web/ClientApp/android/app/src/main/AndroidManifest.xml).

- **Own scheme**, `org.notframework.sample://signin` in the sample: needs no domain, so it works for local tests. Any other app on the device can claim the same scheme and start a sign-in of its own with it, and the secret does not protect against that.
- **Verified app link**, for example `https://app.example.com/signin`: use this for a real app, because Android gives the address only to the app that the domain names. Put `android:autoVerify="true"` on the intent filter, with the scheme `https`, the host and the path, and serve `https://app.example.com/.well-known/assetlinks.json` with the app's package name and the SHA-256 fingerprint of its signing certificate. See [Android's documentation](https://developer.android.com/training/app-links).

### Try it with a local Keycloak

Configure the provider as described in `Program.cs` and register `http://localhost:5180/signin-keycloak` as a redirect URI of the Keycloak client. The device's browser must reach Keycloak under the same address as the server does. For a Keycloak on port 8080 of this computer, that is `http://localhost:8080` and one more `adb reverse tcp:8080 tcp:8080`. The server refuses a provider without `https` unless you allow it, for development only, after `AddNotSecurity`:

```csharp
builder.Services.Configure<OpenIdConnectOptions>("keycloak", o => o.RequireHttpsMetadata = false);
```

[Back to the wiki](Home.md)
