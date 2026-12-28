import { useEffect, useMemo, useState } from 'react';
import { Alert, AppShell, Box, Burger, Button, Group, MantineProvider, Menu, ScrollArea, SegmentedControl, Select, Title, type MantineColorScheme, type MantineThemeOverride } from '@mantine/core';
import { DatesProvider } from '@mantine/dates';
import { useDisclosure } from '@mantine/hooks';
import dayjs from 'dayjs';
import '@mantine/core/styles.css';
import '@mantine/dates/styles.css';
import './not-ui.less';
import './controls/builtIn';
import { api, setLanguage, type Me, type MenuView } from './api';
import { LoginView } from './views/LoginView';
import { useNavigation } from './route';
import { withAccent } from './theme';
import { MenuNav } from './views/MenuNav';
import { useWorkflows } from './views/Workflow';
import { ListView } from './views/ListView';
import { FormView } from './views/FormView';
import { PasswordDialog } from './views/PasswordDialog';

export interface NotAppProps {
  /** Shown in the header. */
  title?: string;
  /** The global menu shown as navigation (default "main", a menu of System.Object). */
  menu?: string;
  /** Languages to switch between (default: the project's, from the server); the first is used unless the browser's is one of them. */
  languages?: string[];
  /** Mantine's theme; the accent colour the layers set goes over its primaryColor (its own colors may be named there). */
  theme?: MantineThemeOverride;
  /** The light (default) or dark theme, or auto: as the user's system has it. */
  colorScheme?: MantineColorScheme;
}

/** An app shell around the server's UI: its menu as navigation, its lists and forms as views. */
export function NotApp({ title = 'NotFramework', menu = 'main', languages: only, theme: given, colorScheme = 'light' }: NotAppProps) {
  const browser = navigator.language.slice(0, 2);
  const [chosen, setCurrent] = useState<string | null>(null);
  const [nav, setNav] = useState<MenuView | null>(null);
  const [changingPassword, setChangingPassword] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [opened, { toggle, close }] = useDisclosure();
  const { route, visit } = useNavigation();
  const workflows = useWorkflows();
  // Who is signed in (with security on the server); the views follow the user and their tenant.
  const [me, setMe] = useState<Me | null>(null);
  // Until the server has said which languages there are, the browser's: the server answers in its default for another one.
  const languages = only ?? (me ? me.languages ?? ['en', 'de'] : [browser]);
  const wanted = chosen ?? browser;
  const language = languages.includes(wanted) ? wanted : languages[0];

  const theme = useMemo(() => withAccent(given, me?.accent), [given, me?.accent]);

  setLanguage(language);
  dayjs.locale(language);
  useEffect(() => {
    const load = () => api.me().then(setMe).catch(e => setError(e.message));
    load();
    window.addEventListener('not:signed-out', load);
    return () => window.removeEventListener('not:signed-out', load);
  }, [language]);
  const signedIn = me !== null && (!me.security || !!me.user);
  const who = `${me?.user?.oid ?? ''}/${me?.tenant?.oid ?? ''}`;
  useEffect(() => {
    if (signedIn) api.menu(menu).then(setNav).catch(e => setError(e.message));
  }, [menu, language, signedIn, who]);

  if (!me) return error && <MantineProvider theme={theme} defaultColorScheme={colorScheme}><Alert color="red">{error}</Alert></MantineProvider>;
  if (!signedIn)
    return <MantineProvider theme={theme} defaultColorScheme={colorScheme}><LoginView me={me} title={title} onSignedIn={setMe} /></MantineProvider>;

  // A new language, user or tenant renders every view again, so texts and data come for them; a list also starts again
  // when it is navigated to, with the search and filters of the URL.
  const view = route.view === 'list' ? <ListView key={`${language}${who}/${visit}`} {...route} />
    : route.view === 'form' ? <FormView key={`${language}${who}${route.entity}${route.oid}${route.form}`} {...route} />
    : null;
  const user = me.user;
  // In the header, or on a small screen below the navigation.
  const tenants = user && (me.tenants?.length ?? 0) > 1 && (
    <Select size="xs" w={160} allowDeselect={false} value={String(me.tenant?.oid ?? '')}
      data={me.tenants!.map(t => ({ value: String(t.oid), label: t.name }))}
      onChange={v => v && api.tenant(Number(v)).then(setMe).catch(e => setError(e.message))} />
  );
  const languageChoice = languages.length > 1 && <SegmentedControl size="xs" data={languages} value={language} onChange={setCurrent} />;

  return (
    <MantineProvider theme={theme} defaultColorScheme={colorScheme}>
      <DatesProvider settings={{ locale: language }}>
      <AppShell header={{ height: 56 }} navbar={{ width: 260, breakpoint: 'sm', collapsed: { mobile: !opened } }} padding="md">
        <AppShell.Header>
          <Group h="100%" px="md" justify="space-between" wrap="nowrap">
            <Group wrap="nowrap" miw={0}>
              <Burger opened={opened} onClick={toggle} hiddenFrom="sm" size="sm" />
              <Title order={4} lineClamp={1}>{title}</Title>
            </Group>
            <Group gap="sm" wrap="nowrap">
              <Box visibleFrom="sm">{tenants}</Box>
              {user && (
                <Menu position="bottom-end">
                  <Menu.Target><Button size="xs" variant="subtle">{user.name}</Button></Menu.Target>
                  <Menu.Dropdown>
                    {user.canChangePassword && <Menu.Item onClick={() => setChangingPassword(true)}>{me.texts?.changePassword}</Menu.Item>}
                    <Menu.Item onClick={() => api.logout().then(setMe).catch(e => setError(e.message))}>{me.texts?.signOut}</Menu.Item>
                  </Menu.Dropdown>
                </Menu>
              )}
              <Box visibleFrom="sm">{languageChoice}</Box>
            </Group>
          </Group>
        </AppShell.Header>
        <AppShell.Navbar p="xs">
          <AppShell.Section grow component={ScrollArea}>{nav && <MenuNav items={nav.items} run={workflows.start} onChosen={close} />}</AppShell.Section>
          {(tenants || languageChoice) && (
            <AppShell.Section hiddenFrom="sm" pt="xs"><Group justify="space-between">{tenants}{languageChoice}</Group></AppShell.Section>
          )}
        </AppShell.Navbar>
        <AppShell.Main>
          {error && <Alert color="red">{error}</Alert>}
          {workflows.dialog}
          {changingPassword && me.texts && <PasswordDialog texts={me.texts} onClose={() => setChangingPassword(false)} />}
          {view}
        </AppShell.Main>
      </AppShell>
      </DatesProvider>
    </MantineProvider>
  );
}
