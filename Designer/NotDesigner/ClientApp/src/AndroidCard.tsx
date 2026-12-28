import { useState } from 'react';
import { Alert, Button, Card, Group, Modal, Stack, Text, TextInput, Title } from '@mantine/core';
import { api, type ProjectSummary } from './api';

/** What the server takes as an app ID. */
const APP_ID = /^[a-z][a-z0-9]*(\.[a-z][a-z0-9]*)+$/;

/** An ID to start from: the namespace, e.g. acme.shop for Acme.Shop; a single name goes behind app. */
export function suggestedAppId(name: string) {
  const parts = name.toLowerCase().split('.').map(p => p.replace(/[^a-z0-9]/g, '').replace(/^[0-9]+/, '')).filter(Boolean);
  return parts.length === 0 ? '' : parts.length === 1 ? `app.${parts[0]}` : parts.join('.');
}

export function AppIdInput({ value, onChange }: { value: string; onChange: (id: string) => void }) {
  return (
    <TextInput label="App ID" placeholder="com.acme.shop" required value={value} onChange={e => onChange(e.currentTarget.value)}
      description="How Android and the store know the app, usually your domain reversed. It cannot change once the app is published."
      error={value && !APP_ID.test(value) ? 'At least two parts of lower-case letters and digits, with dots between them.' : undefined} />
  );
}

/** Whether the application has an Android app, and adding or removing it. */
export function AndroidCard({ project, android, onChanged }: { project: ProjectSummary; android: boolean; onChanged: (p: ProjectSummary, log: string[]) => void }) {
  const [asking, setAsking] = useState(false);
  const [removing, setRemoving] = useState(false);   // kept while the dialog closes, when android has changed already
  const [appId, setAppId] = useState('');
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const ask = () => { setAppId(suggestedAppId(project.name)); setProblem(null); setRemoving(android); setAsking(true); };
  const change = async () => {
    setBusy(true); setProblem(null);
    try {
      const done = removing ? await api.removeAndroid(project.path) : await api.addAndroid(project.path, appId);
      setAsking(false);
      onChanged(done.project, [...done.log, removing ? 'Next, in ClientApp: npm install.' : 'Next, in ClientApp: npm install, then npm run app, then npx cap run android.']);
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  return (
    <Card withBorder>
      <Group justify="space-between" mb="xs">
        <Title order={5}>Android app</Title>
        <Button size="xs" variant="light" color={android ? 'red' : undefined} aria-label={android ? 'Remove Android app' : 'Add Android app'} onClick={ask}>{android ? 'Remove' : 'Add'}</Button>
      </Group>
      <Text size="sm" c="dimmed">{android ? 'The client is also packed into an Android app (ClientApp/android).' : 'The client can also be packed into an Android app, for phones and the store.'}</Text>
      <Modal opened={asking} onClose={() => { if (!busy) setAsking(false); }} title={removing ? 'Remove Android app' : 'Add Android app'} centered>
        <form onSubmit={e => { e.preventDefault(); if (removing || APP_ID.test(appId)) void change(); }}>
          <Stack gap="sm">
            {removing ? (
              <>
                <Text size="sm">Remove the Android app from {project.name}? The web application stays as it is.</Text>
                <Alert color="orange">The folder ClientApp/android is deleted, also what was changed in it by hand. Apps that are installed can no longer sign in once the server is deployed.</Alert>
              </>
            ) : (
              <>
                <AppIdInput value={appId} onChange={setAppId} />
                <Text size="xs" c="dimmed">Building it needs Android Studio. The server gets the settings the app signs in with (appsettings.json).</Text>
              </>
            )}
            {problem && <Alert color="red" style={{ overflowWrap: 'anywhere' }}>{problem}</Alert>}
            <Group justify="flex-end">
              <Button variant="default" disabled={busy} onClick={() => setAsking(false)}>Cancel</Button>
              <Button type="submit" color={removing ? 'red' : undefined} loading={busy} disabled={!removing && !APP_ID.test(appId)}>{removing ? 'Remove' : 'Add'}</Button>
            </Group>
          </Stack>
        </form>
      </Modal>
    </Card>
  );
}
