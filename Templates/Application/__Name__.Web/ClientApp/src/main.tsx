import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { NotApp } from '@not/ui';

// Own controls are registered here (registerControl from @not/ui) for features whose style names them.
createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <NotApp title="__Name__" />
  </StrictMode>,
);
