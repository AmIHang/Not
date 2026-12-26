import { useState } from 'react';
import { Alert, Button, Center, Paper, PasswordInput, Stack, TextInput, Title } from '@mantine/core';
import { api, type Me } from '../api';

/** Signing in: with username and password where the server offers it (development). */
export function LoginView({ me, title, onSignedIn }: { me: Me; title: string; onSignedIn: (me: Me) => void }) {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const texts = me.texts!;

  const signIn = async () => {
    setBusy(true);
    setProblem(null);
    try {
      onSignedIn(await api.login(username, password));
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Center h="100vh" className="not-login">
      <Paper withBorder shadow="sm" p="lg" w={340}>
        <form onSubmit={e => { e.preventDefault(); void signIn(); }}>
          <Stack>
            <Title order={3}>{title}</Title>
            {me.passwordLogin && (
              <>
                <TextInput label={texts.username} value={username} onChange={e => setUsername(e.currentTarget.value)} autoComplete="username" data-autofocus />
                <PasswordInput label={texts.password} value={password} onChange={e => setPassword(e.currentTarget.value)} autoComplete="current-password" />
                {problem && <Alert color="red">{problem}</Alert>}
                <Button type="submit" loading={busy} disabled={!username}>{texts.signIn}</Button>
              </>
            )}
          </Stack>
        </form>
      </Paper>
    </Center>
  );
}
