import { useEffect, useState } from 'react';
import { Alert, AppShell, Burger, Group, MantineProvider, SegmentedControl, Title, type MantineThemeOverride } from '@mantine/core';
import { DatesProvider } from '@mantine/dates';
import { useDisclosure } from '@mantine/hooks';
import dayjs from 'dayjs';
import '@mantine/core/styles.css';
import '@mantine/dates/styles.css';
import './not-ui.less';
import './controls/builtIn';
import { api, setLanguage, type MenuView } from './api';
import { useRoute } from './route';
import { MenuNav } from './views/MenuNav';
import { useWorkflows } from './views/Workflow';
import { ListView } from './views/ListView';
import { FormView } from './views/FormView';

export interface NotAppProps {
  /** Shown in the header. */
  title?: string;
  /** The global menu shown as navigation (default "main", a menu of System.Object). */
  menu?: string;
  /** UI cultures to switch between; the first is used unless the browser's language is one of them. */
  languages?: string[];
  theme?: MantineThemeOverride;
}

/** An app shell around the server's UI: its menu as navigation, its lists and forms as views. */
export function NotApp({ title = 'NotFramework', menu = 'main', languages = ['en', 'de'], theme }: NotAppProps) {
  const browser = navigator.language.slice(0, 2);
  const [language, setCurrent] = useState(languages.includes(browser) ? browser : languages[0]);
  const [nav, setNav] = useState<MenuView | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [opened, { toggle }] = useDisclosure();
  const route = useRoute();
  const workflows = useWorkflows();

  setLanguage(language);
  dayjs.locale(language);
  useEffect(() => {
    api.menu(menu).then(setNav).catch(e => setError(e.message));
  }, [menu, language]);

  // A new language renders every view again, so texts come in that language.
  const view = route.view === 'list' ? <ListView key={language + route.entity + route.list + route.lookup} {...route} />
    : route.view === 'form' ? <FormView key={`${language}${route.entity}${route.oid}${route.form}`} {...route} />
    : null;

  return (
    <MantineProvider theme={theme}>
      <DatesProvider settings={{ locale: language }}>
      <AppShell header={{ height: 56 }} navbar={{ width: 260, breakpoint: 'sm', collapsed: { mobile: !opened } }} padding="md">
        <AppShell.Header>
          <Group h="100%" px="md" justify="space-between">
            <Group>
              <Burger opened={opened} onClick={toggle} hiddenFrom="sm" size="sm" />
              <Title order={4}>{title}</Title>
            </Group>
            {languages.length > 1 && <SegmentedControl size="xs" data={languages} value={language} onChange={setCurrent} />}
          </Group>
        </AppShell.Header>
        <AppShell.Navbar p="xs">{nav && <MenuNav items={nav.items} run={workflows.start} />}</AppShell.Navbar>
        <AppShell.Main>
          {error && <Alert color="red">{error}</Alert>}
          {workflows.dialog}
          {view}
        </AppShell.Main>
      </AppShell>
      </DatesProvider>
    </MantineProvider>
  );
}
