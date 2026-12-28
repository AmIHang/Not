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

## Controls

A feature's control is found by its style's `control-source`, else its `gui`, else its type. Built in: `text`,
`multiline`, `number`, `checkbox`, `date` (style `dateMode`: date, time, dateTime), `color` (a string property holding
`#rrggbb`: a text field with a colour picker next to it), `select` (items), `dropdown`, `lookup` (references) and `label`,
also under the names `TextBox`, `DatePicker`, `ColorPicker` and `Label`. Own controls may use `ColorField` and
`ColorButton`, too. A project registers its
own with `registerControl(name, Component)`; a control gets `ControlProps` (field, value, onChange, label, error,
readOnly, owner, mode) and may be written without Mantine.

## Accent colour and dark theme

The layers of the project set the accent colour in their UI files (`accent: teal`, or by theme
`accent: { "": teal, dark: cyan }`; a theme without one of its own takes the one for every theme, `""`). It is a hex
colour (`accent: "#12b886"`, in quotes; its shades are made from it), one of Mantine's palette, or one of the app's own: `<NotApp theme={{ colors: { brand: [...] } }} />`, then `accent: brand`.
Without one, the app's `primaryColor` counts (Mantine's default: blue). `<NotApp colorScheme="dark" />` shows the dark
theme, `"auto"` the one of the user's system; the default is `"light"`.

## Styles

Own styles are LESS (`src/not-ui.less`), class names prefixed with `not-`.
