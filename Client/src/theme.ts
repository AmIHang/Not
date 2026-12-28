import { DEFAULT_THEME, virtualColor, type MantineColorsTuple, type MantineThemeOverride } from '@mantine/core';
import { toHex } from './controls/ColorField';

/** The accent colour the server's layers set, by theme; "" is the one for every theme not named. */
export type Accent = Record<string, string>;

/** The palette's name of the accent, when light and dark have different ones. */
const ACCENT = 'not-accent';

/** The ten shades of a hex colour, light to dark: the colour itself at the place given, towards white above it, towards black below. */
function shadesOf(hex: string, at: number): MantineColorsTuple {
  const rgb = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16));
  const towards = (to: number, share: number) => `#${rgb.map(c => Math.round(c + (to - c) * share).toString(16).padStart(2, '0')).join('')}`;
  return Array.from({ length: 10 }, (_, i) =>
    i < at ? towards(255, 0.92 * ((at - i) / at) ** 0.8) : towards(0, 0.45 * ((i - at) / Math.max(1, 9 - at)) ** 0.9)) as unknown as MantineColorsTuple;
}

/**
 * The theme with the accent colour of the layers as its primary colour: in the light and in the dark theme its own
 * colour if there is one, else the one for every theme, else the primary colour of the theme given. A hex colour gets its
 * shades here; a name that is in no palette (Mantine's, or the colors of the theme given) counts as not set.
 */
export function withAccent(theme: MantineThemeOverride | undefined, accent: Accent | null | undefined): MantineThemeOverride | undefined {
  if (!accent) return theme;
  const made: Record<string, MantineColorsTuple> = {};
  const primaryShade = theme?.primaryShade ?? DEFAULT_THEME.primaryShade;
  const known = (scheme: 'light' | 'dark', name: string | undefined) => {
    if (!name) return undefined;
    const hex = name.startsWith('#') ? toHex(name) : undefined;
    if (hex) {
      // The colour itself where the scheme takes its filled shade from: buttons have exactly it.
      made[`${ACCENT}-${scheme}`] = shadesOf(hex, typeof primaryShade === 'number' ? primaryShade : primaryShade[scheme] ?? 6);
      return `${ACCENT}-${scheme}`;
    }
    if (name in DEFAULT_THEME.colors || name in (theme?.colors ?? {})) return name;
    console.warn(`The accent colour '${name}' is in no palette of the theme.`);
    return undefined;
  };
  const of = (scheme: 'light' | 'dark') => known(scheme, accent[scheme]) ?? known(scheme, accent['']) ?? theme?.primaryColor ?? DEFAULT_THEME.primaryColor;
  const light = of('light');
  const dark = of('dark');
  if (light === dark) return { ...theme, primaryColor: light };
  return {
    ...theme,
    primaryColor: ACCENT,
    // Any colour may come: a light one gets black text.
    autoContrast: theme?.autoContrast ?? Object.keys(made).length > 0,
    colors: { ...theme?.colors, ...made, [ACCENT]: virtualColor({ name: ACCENT, light, dark }) },
  };
}
