// The steps of a workflow or an event, put together by drag and drop: one below the other, an if with its then and
// else branches; the chosen step's settings beside them.
import { useState, type DragEvent, type ReactNode } from 'react';
import { Badge, Button, Checkbox, Group, Paper, Select, Stack, TagsInput, Text, TextInput, Title, Tooltip } from '@mantine/core';
import type { UiEntity, Yaml, YamlObject } from './api';
import { ExpressionField, MessageField } from './uiFields';
import { yamlType } from './modelState';
import { get, isObject, set, textOf } from './uiState';

type Kind = 'script' | 'set' | 'create' | 'save' | 'delete' | 'if' | 'message' | 'question' | 'selectObject' | 'editForm' | 'showForm' | 'service';

const KINDS: { kind: Kind; label: string; hint: string; make: (first: string) => Yaml }[] = [
  { kind: 'script', label: 'Script', hint: 'An expression run for what it does, e.g. context.Approve()', make: () => 'context.Method()' },
  { kind: 'set', label: 'Set', hint: 'A feature of the object, or a variable, to a value', make: first => ({ feature: first, value: '""' }) },
  { kind: 'create', label: 'Create', hint: 'A new object of an entity, or a view model, as a variable', make: () => ({ entity: '', variable: 'created' }) },
  { kind: 'save', label: 'Save', hint: 'Keeps what the workflow changed so far', make: () => ({}) },
  { kind: 'delete', label: 'Delete', hint: 'An object (default: the context)', make: () => ({}) },
  { kind: 'if', label: 'If', hint: 'Then or else, as a test is true or not', make: () => ({ test: 'true', then: [] }) },
  { kind: 'message', label: 'Message', hint: 'Shows a text and waits until the user confirms it', make: () => ({ text: { '': 'Done.' } }) },
  { kind: 'question', label: 'Question', hint: 'Asks yes or no; without a variable, no ends the workflow', make: () => ({ text: { '': 'Sure?' } }) },
  { kind: 'selectObject', label: 'Select object', hint: 'Lets the user choose an object of an entity', make: () => ({ entity: '', variable: 'chosen' }) },
  { kind: 'editForm', label: 'Edit form', hint: 'Shows a form of an object or view model in a dialog; what the user confirms goes to the object, a Save step keeps it', make: () => ({}) },
  { kind: 'showForm', label: 'Show form', hint: 'Opens a form of an object when the workflow is done', make: () => ({}) },
  { kind: 'service', label: 'Service', hint: 'A module service as a variable, to call its methods in later steps', make: () => ({ type: '', variable: 'service' }) },
];

/** What events may do: steps that ask nothing and save nothing. */
export const EVENT_KINDS: Kind[] = ['script', 'set', 'create', 'delete', 'if', 'service'];

type Step = YamlObject;
const kindOf = (step: Step): Kind => (KINDS.find(k => k.kind in step)?.kind ?? 'script');
const bodyOf = (step: Step) => step[kindOf(step)];
const stepsOf = (v: Yaml | undefined): Step[] => (Array.isArray(v) ? v.filter(isObject) : []);
const str = (v: Yaml | undefined) => (v === undefined || v === null ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v));

/** A list of steps: the top one (no steps), or a branch of an if: its index and then or else. */
type ListAt = { index: number; slot: 'then' | 'else' }[];
type StepAt = { list: ListAt; index: number };
const same = (a: StepAt | null, b: StepAt | null) => !!a && !!b && JSON.stringify(a) === JSON.stringify(b);

function listAt(root: Step[], at: ListAt): Step[] {
  let list = root;
  for (const { index, slot } of at) {
    const body = list[index].if as YamlObject;
    list = (Array.isArray(body[slot]) ? body[slot] : (body[slot] = [])) as Step[];
  }
  return list;
}

/** The variables a step can use: those the steps before it make (on its way down through the ifs). */
function variablesBefore(root: Step[], at: StepAt): string[] {
  const names: string[] = [];
  const collect = (steps: Step[], upTo: number) => steps.slice(0, upTo).forEach(s => {
    const v = get(bodyOf(s), ['variable']);
    if (typeof v === 'string' && v) names.push(v);
  });
  let list = root;
  for (const { index, slot } of at.list) {
    collect(list, index);
    list = stepsOf(get(list[index].if, [slot]));
  }
  collect(list, at.index);
  return [...new Set(names)];
}

/** What a step does, in a few words. */
function summary(step: Step, language: string): string {
  const kind = kindOf(step), b = bodyOf(step);
  const text = (v: Yaml | undefined) => (isObject(v) && typeof v.ref === 'string' ? `«${v.ref}»` : textOf(v, language) ?? textOf(v, '') ?? '');
  switch (kind) {
    case 'script': return str(b);
    case 'set': return `${str(get(b, ['variable'])) || `${str(get(b, ['object'])) ? `${str(get(b, ['object']))}.` : ''}${str(get(b, ['feature']))}`} = ${str(get(b, ['value']))}`;
    case 'create': {
      const values = get(b, ['arguments']);
      return `${str(get(b, ['variable']))} = new ${str(get(b, ['entity'])).split('.').pop()}${isObject(values) ? `(${Object.values(values).map(str).join(', ')})` : ''}`;
    }
    case 'save': return 'save the changes';
    case 'delete': return `delete ${str(get(b, ['object'])) || 'the object'}`;
    case 'if': return `if ${str(get(b, ['test']))}`;
    case 'message': return `“${text(get(b, ['text']))}”`;
    case 'question': return `“${text(get(b, ['text']))}”${get(b, ['variable']) ? ` → ${str(get(b, ['variable']))}` : ' (no ends it)'}`;
    case 'selectObject': return `${str(get(b, ['variable']))} = choose ${str(get(b, ['entity'])).split('.').pop()}`;
    case 'editForm': return `edit ${str(get(b, ['object'])) || 'the object'} in ${str(get(b, ['form'])) || 'its form'}`;
    case 'showForm': return `show ${str(get(b, ['form'])) || 'the form'} of ${str(get(b, ['object'])) || 'the object'}`;
    case 'service': return `${str(get(b, ['variable']))} = service ${str(get(b, ['type'])).split('.').pop()}`;
  }
}

interface Drag { from?: StepAt; step?: Step }
const DRAG = 'application/x-not-step';
let dragging: Drag | null = null;

/** Moves a step, or puts a new one, at a place; false where it cannot go (into itself). */
function place(root: Step[], drag: Drag, to: StepAt): boolean {
  const step = drag.from ? listAt(root, drag.from.list)[drag.from.index] : structuredClone(drag.step!);
  let target = structuredClone(to);
  if (drag.from) {
    const from = drag.from;
    const depth = from.list.length;
    const inside = target.list.length > depth && JSON.stringify(target.list.slice(0, depth)) === JSON.stringify(from.list) && target.list[depth].index === from.index;
    if (inside) return false;
    listAt(root, from.list).splice(from.index, 1);
    const sameList = JSON.stringify(target.list.slice(0, depth)) === JSON.stringify(from.list);
    if (sameList && target.list.length === depth && target.index > from.index) target.index--;
    else if (sameList && target.list.length > depth && target.list[depth].index > from.index)
      target = { ...target, list: target.list.map((s, i) => (i === depth ? { ...s, index: s.index - 1 } : s)) };
  }
  listAt(root, target.list).splice(target.index, 0, step);
  return true;
}

export function StepBuilder({ steps, kinds, entity, entities, languages, onChange }: {
  steps: Step[]; kinds?: Kind[]; entity: UiEntity; entities: UiEntity[]; languages: string[];
  /** Changes the steps (a copy of them: the step changes it). */
  onChange: (step: (steps: Step[]) => void) => void;
}) {
  const [chosen, setChosen] = useState<StepAt | null>(null);
  const [over, setOver] = useState<string | null>(null);
  const language = languages.find(l => l) ?? '';
  const allowed = KINDS.filter(k => !kinds || kinds.includes(k.kind));
  const first = entity.members.find(m => m.kind === 'property')?.name ?? '';
  const chosenStep = chosen ? listAt(structuredClone(steps), chosen.list)[chosen.index] : undefined;

  const drop = (to: StepAt) => (e: DragEvent) => {
    e.preventDefault();
    e.stopPropagation();
    setOver(null);
    const drag = dragging;
    dragging = null;
    if (!drag || !place(structuredClone(steps), drag, to)) return;
    onChange(s => { place(s, drag, to); });
    setChosen(null);
  };
  const Zone = ({ at }: { at: StepAt }) => {
    const key = JSON.stringify(at);
    return (
      <div className={`fb-zone${over === key ? ' fb-zone-over' : ''}`}
        onDragOver={e => { if (e.dataTransfer.types.includes(DRAG)) { e.preventDefault(); e.stopPropagation(); setOver(key); } }}
        onDragLeave={() => setOver(o => (o === key ? null : o))} onDrop={drop(at)} />
    );
  };

  const render = (list: Step[], at: ListAt): ReactNode => (
    <div className="sb-list">
      <Zone at={{ list: at, index: 0 }} />
      {list.map((step, i) => {
        const here = { list: at, index: i };
        const kind = kindOf(step);
        return (
          <div key={`${JSON.stringify(at)}-${i}`}>
            <div className={`sb-step sb-${kind}${same(chosen, here) ? ' fb-chosen' : ''}`} draggable
              onDragStart={e => { e.stopPropagation(); dragging = { from: here }; e.dataTransfer.setData(DRAG, '1'); e.dataTransfer.effectAllowed = 'move'; }}
              onDragEnd={() => { dragging = null; setOver(null); }}
              onClick={e => { e.stopPropagation(); setChosen(here); }}>
              <Group gap={6} wrap="nowrap">
                <Badge size="xs" variant="light" color={kind === 'if' ? 'grape' : ['message', 'question', 'selectObject', 'editForm', 'showForm'].includes(kind) ? 'teal' : kind === 'save' ? 'green' : 'blue'}>
                  {KINDS.find(k => k.kind === kind)!.label}</Badge>
                <Text size="sm" ff={['script', 'set', 'if'].includes(kind) ? 'monospace' : undefined} truncate>{summary(step, language)}</Text>
              </Group>
              {kind === 'if' && (
                <div className="sb-branches">
                  {(['then', 'else'] as const).map(slot => (
                    <div key={slot} className="sb-branch">
                      <Text size="xs" c="dimmed" tt="uppercase">{slot}</Text>
                      {slot === 'else' && !Array.isArray(get(step.if, ['else']))
                        ? <Text size="xs" c="dimmed">none</Text>
                        : render(stepsOf(get(step.if, [slot])), [...at, { index: i, slot }])}
                    </div>
                  ))}
                </div>
              )}
            </div>
            <Zone at={{ list: at, index: i + 1 }} />
          </div>
        );
      })}
    </div>
  );

  return (
    <div className="fb">
      <div className="fb-preview" onClick={() => setChosen(null)}>
        {steps.length === 0 && <Text size="xs" c="dimmed" mb="xs">Drag steps from the right in here.</Text>}
        {render(steps, [])}
      </div>
      <Stack gap="sm" className="fb-side">
        <div>
          <Text size="xs" fw={600} c="dimmed" mb={4}>STEPS</Text>
          <Group gap={4}>
            {allowed.map(k => (
              <Tooltip key={k.kind} label={k.hint} openDelay={400}>
                <div className="fb-palette-item" draggable
                  onDragStart={e => { dragging = { step: { [k.kind]: k.make(first) } }; e.dataTransfer.setData(DRAG, '1'); e.dataTransfer.effectAllowed = 'copy'; }}
                  onDragEnd={() => { dragging = null; setOver(null); }}>{k.label}</div>
              </Tooltip>
            ))}
          </Group>
        </div>
        {chosenStep && chosen && (
          <StepSettings key={JSON.stringify(chosen)} step={chosenStep} entity={entity} entities={entities} languages={languages}
            names={[...entity.members.map(m => m.name), ...variablesBefore(steps, chosen), 'context', 'session']}
            onChange={step => onChange(s => { listAt(s, chosen.list)[chosen.index] = step; })}
            onRemove={() => { onChange(s => { listAt(s, chosen.list).splice(chosen.index, 1); }); setChosen(null); }} />
        )}
      </Stack>
    </div>
  );
}

function StepSettings({ step, entity, entities, languages, names, onChange, onRemove }: {
  step: Step; entity: UiEntity; entities: UiEntity[]; languages: string[]; names: string[];
  onChange: (step: Step) => void; onRemove: () => void;
}) {
  const kind = kindOf(step);
  const body = bodyOf(step);
  const value = (path: string[]) => get(body, path);
  const put = (path: string[], v: Yaml | undefined) => {
    const next = structuredClone(step);
    if (path.length === 0) next[kind] = v ?? '';
    else { if (!isObject(next[kind])) next[kind] = {}; set(next[kind] as YamlObject, path, v === '' ? undefined : v); }
    onChange(next);
  };
  const expr = (label: string, path: string[], placeholder?: string, area?: boolean) => (
    <ExpressionField key={path.join('.')} label={label} value={str(path.length ? value(path) : body)} names={names} placeholder={placeholder} area={area}
      onChange={v => put(path, v)} />
  );
  const variable = (label: string) => (
    <TextInput key={`variable:${str(value(['variable']))}`} size="xs" label={label} defaultValue={str(value(['variable']))}
      onBlur={e => { const v = e.currentTarget.value.trim(); if (v !== str(value(['variable']))) put(['variable'], v); }} />
  );
  // The constructor a create step calls: told apart by the names of its arguments, in any order.
  const created = kind === 'create' ? entities.find(e => e.fullName === str(value(['entity']))) : undefined;
  const given = kind === 'create' && isObject(value(['arguments'])) ? Object.keys(value(['arguments']) as YamlObject) : [];
  const sorted = (parameters: string[]) => [...parameters].sort().join(',');
  const entitySelect = (label: string) => (
    <Select size="xs" label={label} searchable data={entities.filter(e => !e.viewModel).map(e => e.fullName)} value={str(value(['entity'])) || null} onChange={v => put(['entity'], v ?? undefined)} />
  );
  const texts = Object.keys((get(entity.below, ['texts']) as YamlObject) ?? {});
  const message = (
    <>
      <MessageField label="Text" value={value(['text'])} entity={entity.fullName} texts={texts} languages={languages} hint="placeholders {0}, {1}, … for the arguments"
        onChange={v => put(['text'], v)} />
      <TagsInput size="xs" label="Arguments (expressions)" value={(value(['args']) as string[]) ?? []} onChange={v => put(['args'], v.length ? v : undefined)} />
    </>
  );
  const info = KINDS.find(k => k.kind === kind)!;
  return (
    <Paper withBorder p="sm">
      <Group justify="space-between" mb={4}>
        <Title order={6}>{info.label}</Title>
        <Button size="compact-xs" color="red" variant="light" onClick={onRemove}>{kind === 'if' ? 'Remove with its steps' : 'Remove'}</Button>
      </Group>
      <Text size="xs" c="dimmed" mb="xs">{info.hint}</Text>
      <Stack gap={6}>
        {kind === 'script' && expr('Expression', [], 'e.g. context.Approve()', true)}
        {kind === 'set' && <>
          <Group grow align="flex-start">
            <Select size="xs" label="Feature" clearable searchable data={entity.members.map(m => m.name)} value={str(value(['feature'])) || null}
              onChange={v => { const next = structuredClone(step); const b = next.set as YamlObject; if (v) { b.feature = v; delete b.variable; } else delete b.feature; onChange(next); }} />
            <TextInput key={`var:${str(value(['variable']))}`} size="xs" label="or a variable" defaultValue={str(value(['variable']))}
              onBlur={e => { const v = e.currentTarget.value.trim(); const next = structuredClone(step); const b = next.set as YamlObject; if (v) { b.variable = v; delete b.feature; delete b.object; } else delete b.variable; onChange(next); }} />
          </Group>
          {!value(['variable']) && expr('Of the object (default: the context)', ['object'], 'e.g. chosen')}
          {expr('Value (expression)', ['value'], 'e.g. "text", 5, true, null, station')}
        </>}
        {kind === 'create' && <>
          <Select size="xs" label="Entity or view model" searchable data={entities.map(e => e.fullName)} value={str(value(['entity'])) || null}
            onChange={v => { const next = structuredClone(step); const b = next.create as YamlObject; b.entity = v ?? ''; delete b.arguments; onChange(next); }} />
          {created?.viewModel && (created.constructors.length > 0 || given.length > 0) && (
            <Select size="xs" label="Constructor" allowDeselect={false} value={sorted(given)} error={given.length > 0 && !created.constructors.some(c => sorted(c.map(p => p.name)) === sorted(given)) ? 'The view model has no such constructor.' : null}
              data={[[], ...created.constructors].map(c => ({ value: sorted(c.map(p => p.name)), label: `${created.fullName.split('.').pop()}(${c.map(p => `${p.class?.split('.').pop() ?? yamlType(p.type ?? '')} ${p.name}`).join(', ')})` }))}
              onChange={v => {
                const next = structuredClone(step), b = next.create as YamlObject;
                const parameters = created.constructors.find(c => sorted(c.map(p => p.name)) === v) ?? [];
                delete b.arguments;
                if (parameters.length) b.arguments = Object.fromEntries(parameters.map(p => [p.name, str(value(['arguments', p.name])) || (p.class && `.${entity.fullName}`.endsWith(`.${p.class}`) ? 'context' : 'null')]));
                onChange(next);
              }} />
          )}
          {given.map(name => (
            // Never without a value: the step would name another constructor then.
            <ExpressionField key={name} label={name} value={str(value(['arguments', name]))} names={names} placeholder="e.g. context"
              onChange={v => put(['arguments', name], v ?? 'null')} />
          ))}
          {variable('As the variable')}
        </>}
        {kind === 'delete' && expr('Object (default: the context)', ['object'])}
        {kind === 'if' && <>
          {expr('Test', ['test'], 'e.g. sure')}
          <Checkbox size="xs" label="Else: steps when the test is false" checked={Array.isArray(value(['else']))}
            onChange={e => { const on = e.currentTarget.checked; put(['else'], on ? [] : undefined); }} />
        </>}
        {kind === 'message' && <>
          {message}
          <Select size="xs" label="Severity" allowDeselect={false} data={['info', 'warning', 'error']} value={str(value(['severity'])) || 'info'}
            onChange={v => put(['severity'], v === 'info' ? undefined : v ?? undefined)} />
        </>}
        {kind === 'question' && <>{message}{variable('Answer as the variable (empty: no ends the workflow)')}</>}
        {kind === 'selectObject' && <>
          {entitySelect('Entity')}
          {variable('As the variable')}
          <Group grow>
            {expr('Lookup', ['lookup'], 'default')}
            {expr('List', ['list'], 'short')}
          </Group>
          <MessageField label="Title" value={value(['title'])} entity={entity.fullName} texts={texts} languages={languages} onChange={v => put(['title'], v)} />
        </>}
        {kind === 'editForm' && <>{expr('Object (default: the context)', ['object'], 'e.g. created')}{expr('Form', ['form'], 'default')}</>}
        {kind === 'showForm' && <>{expr('Object (default: the context)', ['object'])}{expr('Form', ['form'], 'default')}</>}
        {kind === 'service' && <>
          <TextInput key={`type:${str(value(['type']))}`} size="xs" label="Service (full name of its class, e.g. Shop.Base.DocumentService)" defaultValue={str(value(['type']))}
            onBlur={e => { const v = e.currentTarget.value.trim(); if (v !== str(value(['type']))) put(['type'], v); }} />
          {variable('As the variable')}
        </>}
      </Stack>
    </Paper>
  );
}
