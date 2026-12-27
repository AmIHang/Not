import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { MantineProvider } from '@mantine/core';
import '@mantine/core/styles.css';
import './designer.less';
import { App } from './App';
import { UnsavedGuard } from './files';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <MantineProvider>
      <UnsavedGuard><App /></UnsavedGuard>
    </MantineProvider>
  </StrictMode>,
);
