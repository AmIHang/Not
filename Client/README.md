# @not/ui

Renders the UI a NotFramework server declares: the menu as navigation, lists (search, filter features, sorting,
grouping, paging), forms (features, sections, tiles, tabs, embedded forms; saving with errors per feature) and
lookups (choices found by the server, with search). Built on React and Mantine; React, Mantine and dayjs are peer
dependencies, so a project brings its own versions.

## Use in a project

```jsonc
// package.json of the project's client app
"dependencies": { "@not/ui": "file:../path/to/NotFramework/Client", "react": "...", "@mantine/core": "...", ... }
```

```tsx
import { NotApp, registerControl } from '@not/ui';
import { PhoneBox } from './PhoneBox';

registerControl('PhoneBox', PhoneBox);   // for features with style control-source: PhoneBox
createRoot(document.getElementById('root')!).render(<NotApp title="My app" />);
```

The app's bundler must handle TypeScript and LESS from the package (Vite does) and should dedupe React and Mantine
(`resolve.dedupe`). Calls go to `/ui` on the app's own origin; in development, let the dev server proxy `/ui` to the
host. See `Samples/NotFramework.Sample.Web/ClientApp` for a complete app.

The sign-in page shows the app's icon next to the title: the one `index.html` links as `apple-touch-icon`. Without that
link it shows the title only.

## A server on another origin

An app that does not come from the server itself, such as the sample's Android app, calls `configureApi` before the first
render:

```ts
configureApi({ server: 'https://app.example.com', tokens: { get: readToken, set: storeToken } });
```

`server` goes in front of `/ui`. `tokens` signs in with tokens instead of the cookie, which such an app does not get: the
client keeps the access token in memory, renews it when it has expired, and leaves the refresh token to `get` and `set`
(`null`: forget it). Store it in the device's keystore, not in `localStorage`. Without the call, everything stays on the page's own origin with the cookie. The server must allow both, see the
[Android app](../docs/wiki/Android-App.md) page of the wiki.

With `tokens`, the buttons of sign-in providers are shown only if the app says how to sign in outside of its page:

```ts
configureApi({ server, tokens, browser: { returnUrl: 'org.example.app://signin', open: openAndWait } });
```

`open` gets a URL, opens it in the system's browser and answers with the address the app was opened with afterwards,
which is `returnUrl` with a query. The server must have `returnUrl` among its `AppReturnUrls`. The sample's
[app.ts](../Samples/NotFramework.Sample.Web/ClientApp/src/app.ts) does this with Capacitor.

## Controls

A feature's control is found by its style's `control-source`, else its `gui`, else its type. Built in: `text`,
`multiline`, `number`, `checkbox`, `date` (style `dateMode`: date, time, dateTime), `color` (a string property holding
`#rrggbb`: a text field with a colour picker next to it), `select` (items), `dropdown`, `lookup` (references) and `label`,
also under the names `TextBox`, `DatePicker`, `ColorPicker` and `Label`. Own controls may use `ColorField` and
`ColorButton`, too. A project registers its
own with `registerControl(name, Component)`; a control gets `ControlProps` (field, value, onChange, label, error,
readOnly, owner, mode) and may be written without Mantine.

## Small screens

Below Mantine's `sm` breakpoint the navigation opens with a button and closes once the user chose something, lists show
every row as a card (the first column is its heading) and titles stand above their controls, also with
`title-placement: left`. A list or form whose style names a `mobile-alternative` shows that one instead; which one is
decided when the view opens, so turning the phone keeps what the user typed. Own controls should not need a fixed width.

## Accent colour and dark theme

The layers of the project set the accent colour in their UI files (`accent: teal`, or by theme
`accent: { "": teal, dark: cyan }`; a theme without one of its own takes the one for every theme, `""`). It is a hex
colour (`accent: "#12b886"`, in quotes; its shades are made from it), one of Mantine's palette, or one of the app's own: `<NotApp theme={{ colors: { brand: [...] } }} />`, then `accent: brand`.
Without one, the app's `primaryColor` counts (Mantine's default: blue). `<NotApp colorScheme="dark" />` shows the dark
theme, `"auto"` the one of the user's system; the default is `"light"`.

## Languages

The languages to switch between are the project's (`languages` in the project file, from `GET /ui/auth/me`), the
invariant one first; `<NotApp languages={['en']} />` offers others. Dates are formatted in English and German; for another
language the app imports its locale: `import 'dayjs/locale/fr';`.

## Search bar

A list whose lookup has a `textFilter` or `filterFeatures` shows them in one bar: the quick search, a chip for every
filter in use (with a button to remove it) and *Filter*, which opens the inputs of all filters. A filter feature's own
style `initial-value` filters the list from the start, until the user removes it. What a list is searched and filtered
by is part of the URL (`#/list/Contact?lookup=search&q=ada&f.HomeStation=3`), so it can be linked and is still there
after going back from a form. The bar is exported as `SearchBar` for a project's own views.

## Styles

Own styles are LESS (`src/not-ui.less`), class names prefixed with `not-`.
