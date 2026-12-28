import { useState, type ReactNode } from 'react';
import { Alert, Button, Group, Modal, Stack } from '@mantine/core';
import { conflictOf, ProblemError, type Conflict } from '../api';

/** What the server sends when only warnings of rules stop a save or delete: the warnings and the question to go on. */
interface Warnings { warnings: string[]; question: string; yes: string; no: string }

const warningsOf = (e: unknown): Warnings | null =>
  e instanceof ProblemError && Array.isArray(e.problem?.warnings) ? (e.problem as unknown as Warnings) : null;

type Answer = 'go' | 'reload' | 'stop';
type Asking = { warnings: Warnings } | { conflict: Conflict; message: string };
/** ok false: it was not done; reload: the user wants the current state instead. */
type Result<T> = { ok: true; value: T } | { ok: false; reload: boolean };

/**
 * Runs a save or delete of an object with the version the user sees. When only warnings stop it, or someone else saved the
 * object in the meantime, asks the user and, if they go on, runs it again: accepting the warnings, or with the version there
 * is now (so a further change of others asks again). Other errors are thrown as they are.
 */
export function useWarnings(): {
  run: <T>(action: (accept: boolean, version: number | null) => Promise<T>, version: number | null) => Promise<Result<T>>;
  dialog: ReactNode;
} {
  const [asking, setAsking] = useState<(Asking & { answer: (answer: Answer) => void }) | null>(null);

  const ask = async (question: Asking) => {
    const answer = await new Promise<Answer>(resolve => setAsking({ ...question, answer: resolve }));
    setAsking(null);
    return answer;
  };

  const run = async <T,>(action: (accept: boolean, version: number | null) => Promise<T>, version: number | null): Promise<Result<T>> => {
    let accept = false;
    for (;;) {
      try {
        return { ok: true, value: await action(accept, version) };
      } catch (e) {
        const warnings = accept ? null : warningsOf(e);
        const conflict = conflictOf(e);
        if (!warnings && !conflict) throw e;
        const answer = await ask(warnings ? { warnings } : { conflict: conflict!, message: (e as Error).message });
        if (answer !== 'go') return { ok: false, reload: answer === 'reload' };
        if (warnings) accept = true;
        else if (conflict?.reason === 'changed') version = conflict.version;
      }
    }
  };

  const dialog = asking && (
    <Modal opened onClose={() => asking.answer('stop')} centered withCloseButton={false}>
      {'warnings' in asking ? (
        <Stack>
          {asking.warnings.warnings.map(w => <Alert key={w} color="yellow">{w}</Alert>)}
          {asking.warnings.question}
          <Group justify="flex-end">
            <Button variant="default" onClick={() => asking.answer('stop')}>{asking.warnings.no}</Button>
            <Button onClick={() => asking.answer('go')}>{asking.warnings.yes}</Button>
          </Group>
        </Stack>
      ) : (
        <Stack>
          <Alert color="yellow">{asking.message}</Alert>
          <Group justify="flex-end">
            <Button variant="default" onClick={() => asking.answer('stop')}>{asking.conflict.close}</Button>
            {asking.conflict.reason === 'changed' && (
              <Button color="red" variant="light" onClick={() => asking.answer('go')}>{asking.conflict.goOn}</Button>
            )}
            {asking.conflict.reason === 'changed' && <Button onClick={() => asking.answer('reload')}>{asking.conflict.reload}</Button>}
          </Group>
        </Stack>
      )}
    </Modal>
  );
  return { run, dialog };
}
