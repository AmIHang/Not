// An application's update scripts: what a next one would change (from the schema its scripts lead to, to the model),
// its SQL, and writing it. The app runs the scripts it has not run yet at its start.
import { useState } from 'react';
import { Alert, Badge, Button, Card, Code, Group, Stack, Table, Text, TextInput, Title } from '@mantine/core';
import { schema, type SchemaState } from './api';

export function DatabasePanel({ path }: { path: string }) {
  const [state, setState] = useState<SchemaState | null>(null);
  const [busy, setBusy] = useState<'compare' | 'write' | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [name, setName] = useState('');
  const [showSql, setShowSql] = useState(false);

  const run = async (what: 'compare' | 'write', work: () => Promise<SchemaState>) => {
    setBusy(what);
    setProblem(null);
    try {
      const next = await work();
      setState(next);
      setName('');
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setBusy(null);
    }
  };
  const nameError = name && !/^[A-Za-z0-9_]+$/.test(name) ? 'Letters, digits and _ only' : null;
  const loss = state?.changes.some(c => c.dataLoss) ?? false;
  const suggested = state && state.scripts.length === 0 ? 'Init' : 'e.g. AddPhone';

  return (
    <Card withBorder>
      <Group justify="space-between" mb="xs">
        <Title order={5}>Database</Title>
        <Button size="xs" variant="light" loading={busy === 'compare'} disabled={busy !== null} onClick={() => void run('compare', () => schema.pending(path))}>
          Compare with the model
        </Button>
      </Group>
      <Text size="sm" c="dimmed">
        The app runs the update scripts in <Code>SchemaUpdates</Code> it has not run yet, at its start. A change of the model needs a script:
        compare to see what it would change (the app is built for that, which takes a moment).
      </Text>
      {problem && <Alert color="red" mt="sm" style={{ whiteSpace: 'pre-wrap' }}>{problem}</Alert>}
      {state && (
        <Stack gap="sm" mt="sm">
          {state.file && (
            <Alert color="green" withCloseButton onClose={() => setState({ ...state, file: null })}>
              Written: <Code>SchemaUpdates/{state.file}</Code>. The app runs it at its next start. To move or fix data, add SQL of your own to it before it runs anywhere.
            </Alert>
          )}
          <Text size="sm">
            {state.scripts.length === 0 ? 'No scripts yet.' : `${state.scripts.length} script${state.scripts.length === 1 ? '' : 's'}, the last ${state.scripts[state.scripts.length - 1]}.`}
          </Text>
          {state.changes.length === 0
            ? <Text size="sm" c="green.8">The scripts cover the model.</Text>
            : <>
                {loss && <Alert color="orange">Some changes may lose data: check the script before it runs on a database that matters.</Alert>}
                <Table withTableBorder>
                  <Table.Tbody>
                    {state.changes.map((c, i) => (
                      <Table.Tr key={i}>
                        <Table.Td><Text size="sm" fw={500}>{c.table}</Text></Table.Td>
                        <Table.Td><Text size="sm">{c.text}</Text></Table.Td>
                        <Table.Td>{c.dataLoss && <Badge size="sm" color="orange" variant="light">may lose data</Badge>}</Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
                <Button size="compact-xs" variant="subtle" style={{ alignSelf: 'flex-start' }} onClick={() => setShowSql(s => !s)}>
                  {showSql ? 'Hide the SQL' : `Show the SQL (${state.provider.split('.').pop()})`}
                </Button>
                {showSql && <pre className="ui-diff">{state.sql}</pre>}
              </>}
          <Group gap="xs" align="flex-start">
            <TextInput size="xs" placeholder={suggested} value={name} error={nameError} onChange={e => setName(e.currentTarget.value)} style={{ width: 220 }} />
            <Button size="xs" loading={busy === 'write'} disabled={!name || !!nameError || busy !== null} onClick={() => void run('write', () => schema.write(path, name))}>
              {state.changes.length === 0 ? 'Create an empty script (SQL of your own)' : 'Create the update script'}
            </Button>
          </Group>
        </Stack>
      )}
    </Card>
  );
}
