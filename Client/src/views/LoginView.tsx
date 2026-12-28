import { useState } from 'react';
import { Alert, Button, Center, Divider, Group, Image, Paper, PasswordInput, Stack, TextInput, Title } from '@mantine/core';
import { api, type Me } from '../api';

/** A provider's sign-in came back without a user: the server says so with ?signInFailed (read once, then removed). */
function takeSignInFailed() {
  const url = new URL(window.location.href);
  if (!url.searchParams.has('signInFailed'))
    return false;
  url.searchParams.delete('signInFailed');
  window.history.replaceState(null, '', url);
  return true;
}

/** Signing in: with the server's providers, and with username and password where it offers that (development). */
export function LoginView({ me, title, onSignedIn }: { me: Me; title: string; onSignedIn: (me: Me) => void }) {
  const texts = me.texts!;
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [problem, setProblem] = useState<string | null>(() => (takeSignInFailed() ? texts.externalLoginFailed : null));
  const [busy, setBusy] = useState(false);
  const providers = me.providers ?? [];

  const signIn = async (how: () => Promise<Me>) => {
    setProblem(null);
    try {
      onSignedIn(await how());
    } catch (e) {
      setProblem((e as Error).message);
    }
  };
  const submit = async () => {
    setBusy(true);
    await signIn(() => api.login(username, password));
    setBusy(false);
  };

  // The icon the page names for an installed app, so a new one is entered in one place; a page without one shows none.
  const icon = document.querySelector<HTMLLinkElement>('link[rel="apple-touch-icon"]')?.href;
  const here = window.location.pathname + window.location.search + window.location.hash;

  return (
    <Center h="100vh" className="not-login">
      <Paper withBorder shadow="sm" p="lg" w={340}>
        <form onSubmit={e => { e.preventDefault(); void submit(); }}>
          <Stack>
            <Group wrap="nowrap" gap="sm">
              {icon && <Image src={icon} alt="" w={48} h={48} radius="md" />}
              <Title order={3}>{title}</Title>
            </Group>
            {problem && <Alert color="red">{problem}</Alert>}
            {providers.map(p => {
              const text = texts.signInWith.replace('{0}', p.title);
              return api.signsInOutside()
                ? <Button key={p.name} variant="default" onClick={() => void signIn(() => api.externalSignIn(p.name))}>{text}</Button>
                : <Button key={p.name} component="a" variant="default" href={api.externalLogin(p.name, here)}>{text}</Button>;
            })}
            {providers.length > 0 && me.passwordLogin && <Divider />}
            {me.passwordLogin && (
              <>
                <TextInput label={texts.username} value={username} onChange={e => setUsername(e.currentTarget.value)} autoComplete="username" data-autofocus />
                <PasswordInput label={texts.password} value={password} onChange={e => setPassword(e.currentTarget.value)} autoComplete="current-password" />
                <Button type="submit" loading={busy} disabled={!username}>{texts.signIn}</Button>
              </>
            )}
          </Stack>
        </form>
      </Paper>
    </Center>
  );
}
