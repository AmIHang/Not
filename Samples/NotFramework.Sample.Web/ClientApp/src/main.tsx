import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { NotApp, registerControl } from '@not/ui';
import { PhoneBox } from './PhoneBox';

// The Android app (vite build --mode app); the web app leaves this out.
if (import.meta.env.MODE === 'app') await import('./app');

// The sample's own control, for features whose style says control-source: PhoneBox.
registerControl('PhoneBox', PhoneBox);

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <NotApp title="NotFramework sample" />
  </StrictMode>,
);
