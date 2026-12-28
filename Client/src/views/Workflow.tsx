import { useEffect, useState, type ReactNode } from 'react';
import { Alert, Button, Group, Modal, ScrollArea, Stack, Text, TextInput, UnstyledButton } from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, ProblemError, type Ask, type MenuCommand, type Row, type WorkflowStep } from '../api';
import { navigate } from '../route';

type CustomCommand = Extract<MenuCommand, { workflowType: 'Custom' }>;
type Done = Extract<WorkflowStep, { done: true }>;

/**
 * Runs workflows of Custom commands: shows what they ask in a dialog, sends the answers, and when one ends opens the
 * form it names or reports to onDone (e.g. to load what it saved).
 */
export function useWorkflows(onDone?: (done: Done) => void): { start: (command: CustomCommand, oid?: number) => void; dialog: ReactNode } {
  const [asked, setAsked] = useState<{ run: string; step: number; ask: Ask } | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const go = (step: Promise<WorkflowStep>) => {
    setBusy(true);
    setProblem(null);
    step
      .then(next => {
        if ('ask' in next) return setAsked(next);
        setAsked(null);
        if (next.navigate) navigate({ view: 'form', entity: next.navigate.entity, oid: next.navigate.oid, form: next.navigate.form ?? undefined });
        onDone?.(next);
      })
      .catch(e => {
        setProblem((e as Error).message);
        // A workflow that stopped is gone; a refused answer leaves it waiting for another one.
        if (e instanceof ProblemError && e.problem?.ended) setAsked(null);
      })
      .finally(() => setBusy(false));
  };

  const start = (command: CustomCommand, oid?: number) => go(api.workflow(command.run.entity, command.run.workflow, command.run.forObject ? oid : undefined));
  const answer = (value: unknown) => go(api.answer(asked!.run, asked!.step, value));
  const cancel = () => {
    if (asked) api.cancelWorkflow(asked.run).catch(() => {});
    setAsked(null);
    setProblem(null);
  };

  const dialog = (
    <>
      {problem && !asked && <Alert color="red" withCloseButton onClose={() => setProblem(null)} mb="md">{problem}</Alert>}
      <Modal opened={asked !== null} onClose={cancel} title={asked?.ask.kind === 'selectObject' ? asked.ask.title : undefined} centered>
        {asked && <AskView ask={asked.ask} busy={busy} problem={problem} answer={answer} />}
      </Modal>
    </>
  );
  return { start, dialog };
}

function AskView({ ask, busy, problem, answer }: { ask: Ask; busy: boolean; problem: string | null; answer: (value: unknown) => void }) {
  const alert = problem && <Alert color="red">{problem}</Alert>;
  if (ask.kind === 'message')
    return (
      <Stack>
        <Alert color={ask.severity === 'error' ? 'red' : ask.severity === 'warning' ? 'yellow' : 'blue'}>{ask.text}</Alert>
        {alert}
        <Group justify="flex-end"><Button loading={busy} onClick={() => answer(null)}>{ask.buttons.ok}</Button></Group>
      </Stack>
    );
  if (ask.kind === 'question')
    return (
      <Stack>
        <Text>{ask.text}</Text>
        {alert}
        <Group justify="flex-end">
          <Button variant="default" disabled={busy} onClick={() => answer(false)}>{ask.buttons.no}</Button>
          <Button loading={busy} onClick={() => answer(true)}>{ask.buttons.yes}</Button>
        </Group>
      </Stack>
    );
  return <SelectObject ask={ask} busy={busy} alert={alert} answer={answer} />;
}

/** Objects of the lookup to choose from, searched as the user types. */
function SelectObject({ ask, busy, alert, answer }: {
  ask: Extract<Ask, { kind: 'selectObject' }>; busy: boolean; alert: ReactNode; answer: (value: unknown) => void;
}) {
  const [q, setQ] = useState('');
  const [search] = useDebouncedValue(q, 250);
  const [items, setItems] = useState<Row[]>([]);
  const [searchable, setSearchable] = useState(false);
  const [chosen, setChosen] = useState<number | null>(null);

  useEffect(() => {
    let cancelled = false;
    api.lookup(ask.entity, { lookup: ask.lookup, list: ask.list, q: search || undefined, take: 50 })
      .then(found => {
        if (cancelled || !('lookup' in found)) return;
        setItems(found.items);
        setSearchable(found.searchable);
      })
      .catch(() => {});
    return () => { cancelled = true; };
  }, [ask.entity, ask.lookup, ask.list, search]);

  return (
    <Stack>
      {searchable && <TextInput placeholder="…" value={q} onChange={e => setQ(e.currentTarget.value)} data-autofocus />}
      <ScrollArea.Autosize mah={320}>
        <Stack gap={2}>
          {items.map(item => (
            <UnstyledButton key={item.oid} className="not-choice" data-chosen={item.oid === chosen || undefined}
              onClick={() => setChosen(item.oid)} onDoubleClick={() => answer(item.oid)}>
              {item.text}
            </UnstyledButton>
          ))}
        </Stack>
      </ScrollArea.Autosize>
      {alert}
      <Group justify="flex-end">
        <Button variant="default" disabled={busy} onClick={() => answer(null)}>{ask.buttons.cancel}</Button>
        <Button loading={busy} disabled={chosen === null} onClick={() => answer(chosen)}>{ask.buttons.ok}</Button>
      </Group>
    </Stack>
  );
}
