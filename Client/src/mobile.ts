import { useState } from 'react';
import { useMantineTheme } from '@mantine/core';
import { useMediaQuery } from '@mantine/hooks';

/** Whether the screen is small, e.g. a phone's: where the app shell hides the navigation behind its button (below sm). */
export function useMobile(): boolean {
  const { breakpoints } = useMantineTheme();
  return !useMediaQuery(`(min-width: ${breakpoints.sm})`, true, { getInitialValueInEffect: false });
}

/**
 * Whether the screen was small when the view opened: decides between a list or form and its mobile alternative. Turning
 * the phone does not swap them, which would lose what the user typed.
 */
export function useOpenedMobile(): boolean {
  const mobile = useMobile();
  return useState(mobile)[0];
}
