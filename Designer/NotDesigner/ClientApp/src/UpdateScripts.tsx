// An application's update scripts, which bring its database to its model: a save of the model, a change of the modules or
// languages and a button write the next one when the schema changed. The app is built for that, which takes a moment, so it goes on
// beside the editor.
import { useRef, useState } from 'react';
import { Alert, Badge, Button, Code, Group, Loader, Modal, Stack, Text } from '@mantine/core';
import { schema, type WrittenScript } from './api';

export interface UpdateScripts {
  running: boolean;
  /** The scripts written since the dialog was closed. */
  written: WrittenScript[];
  problem: string | null;
  /** The user asked, and the scripts cover the model already. */
  covered: boolean;
  /** Compares the saved model with the scripts and writes the next one if there are changes; asked: by the user, who hears also that there are none. */
  update: (asked?: boolean) => void;
  close: () => void;
}

/** Lives above the tabs, so what a save started shows on whichever the user is by then. */
export function useUpdateScripts(path: string): UpdateScripts {
  const [running, setRunning] = useState(0);
  const [written, setWritten] = useState<WrittenScript[]>([]);
  const [problem, setProblem] = useState<string | null>(null);
  const [covered, setCovered] = useState(false);
  const last = useRef(0);
  const update = async (asked: boolean) => {
    // Saves in quick succession: the server takes one after the other, and the last one says whether there is a problem.
    const run = ++last.current;
    setRunning(n => n + 1);
    setProblem(null);
    setCovered(false);
    try {
      const script = await schema.update(path, asked);
      if (script.file) setWritten(all => [...all, script]);
      else if (asked && run === last.current) setCovered(true);
    } catch (e) {
      if (run === last.current) setProblem((e as Error).message);
    } finally {
      setRunning(n => n - 1);
    }
  };
  return {
    running: running > 0, written, problem, covered,
    update: (asked = false) => void update(asked),
    close: () => { setWritten([]); setProblem(null); setCovered(false); },
  };
}

/** That the scripts are being compared, for a place without the model's button, which says so itself. */
export function UpdateScriptsRunning({ scripts }: { scripts: UpdateScripts }) {
  return scripts.running && (
    <Group gap="xs">
      <Loader size="xs" />
      <Text size="sm" c="dimmed">Checking the schema…</Text>
    </Group>
  );
}

/** What came of it, once it is done: the scripts written, what went wrong, or, when the user asked, that there is nothing to do. */
export function UpdateScriptsDialog({ scripts }: { scripts: UpdateScripts }) {
  const { written, problem, covered, update, close } = scripts;
  if (!problem && !covered && written.length === 0) return null;
  const loss = written.some(s => s.changes.some(c => c.dataLoss));
  return (
    <Modal opened onClose={close} size="lg" centered
      title={problem ? 'Schema update failed' : written.length === 0 ? 'Schema is up to date' : written.length === 1 ? 'Update script created' : 'Update scripts created'}>
      <Stack gap="sm" style={{ overflowWrap: 'anywhere' }}>
        {problem && <Alert color="red" style={{ whiteSpace: 'pre-wrap' }}>{problem}</Alert>}
        {written.map(s => (
          <div key={s.file}>
            <Code>SchemaUpdates/{s.file}</Code>
            {s.changes.map((c, i) => (
              <Text key={i} size="sm" mt={4}>
                {c.table}: {c.text} {c.dataLoss && <Badge size="sm" color="orange" variant="light">may lose data</Badge>}
              </Text>
            ))}
          </div>
        ))}
        {written.length > 0 && <Text size="sm" c="dimmed">Runs at the next app start.</Text>}
        {loss && <Alert color="orange">Data may be lost. Check the script first.</Alert>}
        <Group justify="flex-end">
          {problem && <Button variant="default" onClick={close}>Close</Button>}
          {problem ? <Button onClick={() => update(true)} data-autofocus>Try again</Button> : <Button onClick={close} data-autofocus>OK</Button>}
        </Group>
      </Stack>
    </Modal>
  );
}
