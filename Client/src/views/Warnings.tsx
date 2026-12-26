import { useState, type ReactNode } from 'react';
import { Alert, Button, Group, Modal, Stack } from '@mantine/core';
import { ProblemError } from '../api';

/** What the server sends when only warnings of rules stop a save or delete: the warnings and the question to go on. */
interface Warnings { warnings: string[]; question: string; yes: string; no: string }

const warningsOf = (e: unknown): Warnings | null =>
  e instanceof ProblemError && Array.isArray(e.problem?.warnings) ? (e.problem as unknown as Warnings) : null;

/**
 * Runs a save or delete; when only warnings stop it, asks the user and, if they go on, runs it again accepting the
 * warnings. `run` gives ok false if the user did not go on; other errors are thrown as they are.
 */
export function useWarnings(): { run: <T>(action: (accept: boolean) => Promise<T>) => Promise<{ ok: true; value: T } | { ok: false }>; dialog: ReactNode } {
  const [asking, setAsking] = useState<{ warnings: Warnings; answer: (go: boolean) => void } | null>(null);

  const run = async <T,>(action: (accept: boolean) => Promise<T>): Promise<{ ok: true; value: T } | { ok: false }> => {
    try {
      return { ok: true, value: await action(false) };
    } catch (e) {
      const warnings = warningsOf(e);
      if (!warnings) throw e;
      const go = await new Promise<boolean>(answer => setAsking({ warnings, answer }));
      setAsking(null);
      return go ? { ok: true, value: await action(true) } : { ok: false };
    }
  };

  const dialog = asking && (
    <Modal opened onClose={() => asking.answer(false)} centered withCloseButton={false}>
      <Stack>
        {asking.warnings.warnings.map(w => <Alert key={w} color="yellow">{w}</Alert>)}
        {asking.warnings.question}
        <Group justify="flex-end">
          <Button variant="default" onClick={() => asking.answer(false)}>{asking.warnings.no}</Button>
          <Button onClick={() => asking.answer(true)}>{asking.warnings.yes}</Button>
        </Group>
      </Stack>
    </Modal>
  );
  return { run, dialog };
}
