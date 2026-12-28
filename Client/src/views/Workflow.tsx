import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Alert, Button, Group, Modal, ScrollArea, Stack, Text, TextInput, UnstyledButton } from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, ProblemError, ValidationError, type Ask, type MenuCommand, type Row, type Value, type WorkflowStep } from '../api';
import { useMobile } from '../mobile';
import { navigate } from '../route';
import { errorTexts, keep, renderItems, toServer } from './FormItems';
import { useWarnings } from './Warnings';

type CustomCommand = Extract<MenuCommand, { workflowType: 'Custom' }>;
type Done = Extract<WorkflowStep, { done: true }>;
interface Asked { run: string; step: number; ask: Ask }

/**
 * Runs workflows of Custom commands: shows what they ask in a dialog, sends the answers, and when one ends opens the
 * form it names or reports to onDone (e.g. to load what it saved).
 */
export function useWorkflows(onDone?: (done: Done) => void): { start: (command: CustomCommand, oid?: number) => void; dialog: ReactNode } {
  const [asked, setAsked] = useState<Asked | null>(null);
  const [problem, setProblem] = useState<Error | null>(null);
  const [busy, setBusy] = useState(false);

  const warnings = useWarnings();

  /** null: the user took the answer back, the workflow waits still. */
  const go = (step: Promise<WorkflowStep | null>) => {
    setBusy(true);
    setProblem(null);
    step
      .then(next => {
        if (!next) return;
        if ('ask' in next) return setAsked(next);
        setAsked(null);
        if (next.navigate) navigate({ view: 'form', entity: next.navigate.entity, oid: next.navigate.oid, form: next.navigate.form ?? undefined });
        onDone?.(next);
      })
      .catch(e => {
        setProblem(e as Error);
        // A workflow that stopped is gone; a refused answer leaves it waiting for another one.
        if (e instanceof ProblemError && e.problem?.ended) setAsked(null);
      })
      .finally(() => setBusy(false));
  };

  const start = (command: CustomCommand, oid?: number) => go(api.workflow(command.run.entity, command.run.workflow, command.run.forObject ? oid : undefined));
  const answer = (value: unknown) =>
    go(warnings.run(accept => api.answer(asked!.run, asked!.step, value, accept), null).then(done => (done.ok ? done.value : null)));
  const cancel = () => {
    if (asked) api.cancelWorkflow(asked.run).catch(() => {});
    setAsked(null);
    setProblem(null);
  };

  const dialog = (
    <>
      {problem && !asked && <Alert color="red" withCloseButton onClose={() => setProblem(null)} mb="md">{problem.message}</Alert>}
      <AskModal asked={asked} busy={busy} problem={problem} answer={answer} onClose={cancel} />
      {warnings.dialog}
    </>
  );
  return { start, dialog };
}

/** Not part of useWorkflows: the app calls that outside of its MantineProvider, which useMobile needs. */
function AskModal({ asked, onClose, ...view }: {
  asked: Asked | null; busy: boolean; problem: Error | null; answer: (value: unknown) => void; onClose: () => void;
}) {
  const mobile = useMobile();
  return (
    <Modal opened={asked !== null} onClose={onClose} title={asked && titleOf(asked.ask)} centered
      // A click beside a form would lose what the user typed.
      {...(asked?.ask.kind === 'editForm' ? { size: 'lg', fullScreen: mobile, closeOnClickOutside: false } : {})}>
      {asked && <AskView key={asked.step} asked={asked} {...view} />}
    </Modal>
  );
}

const titleOf = (ask: Ask) => (ask.kind === 'selectObject' ? ask.title : ask.kind === 'editForm' ? ask.form.title : undefined);

function AskView({ asked, busy, problem, answer }: { asked: Asked; busy: boolean; problem: Error | null; answer: (value: unknown) => void }) {
  const { ask } = asked;
  if (ask.kind === 'editForm') return <EditForm asked={asked} ask={ask} busy={busy} problem={problem} answer={answer} />;
  const alert = problem && <Alert color="red">{problem.message}</Alert>;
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

/** A form in the dialog: like a page's, but its values go to the workflow, which saves them only with a step. */
function EditForm({ asked, ask, busy, problem, answer }: {
  asked: Asked; ask: Extract<Ask, { kind: 'editForm' }>; busy: boolean; problem: Error | null; answer: (value: unknown) => void;
}) {
  // Custom features with auto-update false keep the value they were first shown with.
  const fixed = useRef(new Map<string, Value>()).current;
  const [items, setItems] = useState(() => keep(ask.form.items, fixed));
  const [changes, setChanges] = useState<Record<string, Value>>({});
  const [pending] = useDebouncedValue(changes, 300);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const mobile = useMobile();

  useEffect(() => setErrors(problem instanceof ValidationError ? errorTexts(problem) : {}), [problem]);
  useEffect(() => {
    if (!ask.form.dynamic || Object.keys(pending).length === 0) return;
    let cancelled = false;
    api.evaluateAnswer(asked.run, asked.step, toServer(pending)).then(form => !cancelled && setItems(keep(form.items, fixed))).catch(() => {});
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only unsaved values trigger it
  }, [pending]);

  const general = problem instanceof ValidationError ? errors[''] : problem?.message;
  return (
    <form onSubmit={e => { e.preventDefault(); if (!busy) answer(toServer(changes)); }} noValidate>
      <Stack>
        {ask.form.text && <Text c="dimmed">{ask.form.text}</Text>}
        {renderItems(items, {
          entity: ask.form.entity, oid: ask.form.oid ?? undefined, readOnly: false, dialog: true, mobile, errors,
          value: (name, initial) => (name in changes ? changes[name] : initial),
          change: (name, value) => { setChanges(c => ({ ...c, [name]: value })); setErrors(e => ({ ...e, [name]: '' })); },
        })}
        {general && <Alert color="red">{general}</Alert>}
        <Group justify="flex-end">
          <Button variant="default" disabled={busy} onClick={() => answer(null)}>{ask.buttons.cancel}</Button>
          <Button type="submit" loading={busy}>{ask.buttons.ok}</Button>
        </Group>
      </Stack>
    </form>
  );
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
