// An entity's events: steps the server runs when an object is created, saved or deleted, or a cascade delete. An event
// of below can be switched off, or overridden by one of the same name; the file's own ones are edited here.
import { useState, type ReactNode } from 'react';
import { ActionIcon, Badge, Button, Group, MultiSelect, Paper, SegmentedControl, Select, Stack, Switch, Text, TextInput, Title, Tooltip } from '@mantine/core';
import type { UiEntity, YamlObject } from './api';
import { EVENT_KINDS, StepBuilder } from './StepBuilder';
import { ExpressionField } from './uiFields';
import { entriesOf, isObject, set } from './uiState';

interface Row { id: string; below?: YamlObject; own?: YamlObject }

const ON_TEXT: Record<string, string> = {
  created: 'created (comes into the session, before it is filled in)', saving: 'saving (a commit saves it, new or changed)', deleting: 'deleting (a commit deletes it)',
};
const stepsOf = (e: YamlObject) => (Array.isArray(e.steps) ? e.steps.filter(isObject) : []) as YamlObject[];
const onOf = (e: YamlObject) => String(e.on ?? (e.cascadeDelete !== undefined ? 'deleting' : ''));
/** Only a name and enabled: the entry switches the event of its name on or off. */
const switches = (e: YamlObject) => Object.keys(e).every(k => k === 'name' || k === 'enabled');

function summary(e: YamlObject) {
  if (e.cascadeDelete !== undefined) return `deleting: deletes ${String(e.cascadeDelete)} too`;
  const n = stepsOf(e).length;
  return `${onOf(e) || '?'}${Array.isArray(e.properties) && e.properties.length ? ` of ${e.properties.join(', ')}` : ''} · ${n} step${n === 1 ? '' : 's'}${e.condition ? ' · conditional' : ''}`;
}

export function EventsEditor({ entity, entities, own, languages, origin, onChange }: {
  entity: UiEntity; entities: string[]; own: YamlObject | null; languages: string[];
  origin: (unit: string) => ReactNode; onChange: (step: (own: YamlObject) => void) => void;
}) {
  const below = entriesOf(entity.below, 'events');
  const mine = entriesOf(own ?? undefined, 'events');
  const rows: Row[] = [
    ...below.map(b => ({ id: b.id, below: b.entry, own: mine.find(m => m.id === b.id)?.entry })),
    ...mine.filter(m => !below.some(b => b.id === m.id)).map(m => ({ id: m.id, own: m.entry })),
  ];
  const [chosen, setChosen] = useState<string | null>(rows[0]?.id ?? null);
  const [name, setName] = useState('');
  const row = rows.find(r => r.id === chosen);

  const put = (id: string, entry: YamlObject | undefined) => onChange(o => {
    const list = (Array.isArray(o.events) ? o.events.filter(isObject) : []) as YamlObject[];
    const i = list.findIndex(e => entriesOf({ events: [e] }, 'events')[0]?.id === id);
    if (entry === undefined) { if (i >= 0) list.splice(i, 1); }
    else if (i >= 0) list[i] = entry;
    else list.push(entry);
    set(o, ['events'], list.length ? list : undefined);
  });

  const status = (r: Row) => {
    const switched = !!r.own && !!r.below && switches(r.own);
    const enabled = (switched ? r.own!.enabled : (r.own ?? r.below)?.enabled) !== false;
    return { switched, enabled, replaced: !!r.own && !switched && !!r.below };
  };
  const nameError = name && !/^[A-Za-z_][A-Za-z0-9_]*$/.test(name) ? 'Not a name' : rows.some(r => r.id === name) ? 'Taken' : null;

  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list" style={{ width: 280 }}>
        {rows.map(r => {
          const s = status(r);
          return (
            <div key={r.id} className={`rl-row${chosen === r.id ? ' rl-chosen' : ''}${s.enabled ? '' : ' rl-off'}`} onClick={() => setChosen(r.id)}>
              <Group gap={4} wrap="nowrap" justify="space-between">
                <Text size="sm" fw={500} truncate>{r.id}</Text>
                <Group gap={2} wrap="nowrap">
                  {!s.enabled && <Badge size="xs" color="gray" variant="filled">off</Badge>}
                  {r.own && <span className={r.below ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />}
                </Group>
              </Group>
              <Text size="xs" c="dimmed" truncate>{summary(r.own && !s.switched ? r.own : r.below ?? r.own!)}</Text>
            </div>
          );
        })}
        {rows.length === 0 && <Text size="xs" c="dimmed" p="xs">No events yet.</Text>}
        <Group gap={4} mt="xs" wrap="nowrap" align="flex-start">
          <TextInput size="xs" placeholder="New event" value={name} error={nameError} onChange={e => setName(e.currentTarget.value)} style={{ flex: 1 }} />
          <ActionIcon size="md" variant="light" disabled={!name || !!nameError} title="Add the event"
            onClick={() => { put(name, { name, on: 'saving', steps: [] }); setChosen(name); setName(''); }}>+</ActionIcon>
        </Group>
      </Stack>
      {row && (() => {
        const s = status(row);
        const editable = row.own && !s.switched ? row.own : null;
        return (
          <Stack key={row.id} gap="sm" style={{ flex: 1, minWidth: 0 }}>
            <Group justify="space-between">
              <Group gap={6}><Title order={5}>{row.id}</Title>{origin(`events/${row.id}`)}</Group>
              <Group gap={4}>
                {editable && <Switch size="xs" label="Active" checked={editable.enabled !== false} onChange={e => {
                  const next = structuredClone(editable); if (e.currentTarget.checked) delete next.enabled; else next.enabled = false; put(row.id, next);
                }} />}
                {row.below && !row.own && <>
                  <Button size="compact-xs" variant="light" color="gray" onClick={() => put(row.id, { name: row.id, enabled: false })}>Switch off</Button>
                  <Tooltip label="An event of the same name here replaces the one below">
                    <Button size="compact-xs" variant="light" onClick={() => { const copy = structuredClone(row.below!); delete copy.enabled; put(row.id, { ...copy, name: row.id }); }}>Override</Button>
                  </Tooltip>
                </>}
                {row.below && s.switched && <Button size="compact-xs" variant="light" onClick={() => put(row.id, undefined)}>Switch on again</Button>}
                {row.below && s.replaced && <Button size="compact-xs" variant="subtle" onClick={() => put(row.id, undefined)}>Reset to below</Button>}
                {!row.below && <Button size="compact-xs" color="red" variant="light" onClick={() => { put(row.id, undefined); setChosen(null); }}>Delete</Button>}
              </Group>
            </Group>
            {s.switched && <Text size="sm" c="dimmed">Switched off in this layer (and for derived entities, until one switches it on again).</Text>}
            {!s.switched && !editable && <Badge variant="light" color="gray">From below: Override to change it here</Badge>}
            {!s.switched && (
              <div style={editable ? undefined : { pointerEvents: 'none', opacity: 0.7 }}>
                <EventForm event={editable ?? row.below!} entity={entity} entities={entities} languages={languages} onChange={next => put(row.id, next)} />
              </div>
            )}
          </Stack>
        );
      })()}
    </div>
  );
}

function EventForm({ event, entity, entities, languages, onChange }: {
  event: YamlObject; entity: UiEntity; entities: string[]; languages: string[]; onChange: (event: YamlObject) => void;
}) {
  const edit = (step: (e: YamlObject) => void) => { const next = structuredClone(event); step(next); onChange(next); };
  const cascade = event.cascadeDelete !== undefined;
  const collections = entity.members.filter(m => m.kind === 'collection').map(m => m.name);
  const on = onOf(event);
  return (
    <Stack gap="sm">
      <SegmentedControl size="xs" style={{ alignSelf: 'flex-start' }} value={cascade ? 'cascade' : 'steps'}
        data={[{ value: 'steps', label: 'Runs steps' }, { value: 'cascade', label: 'Deletes a collection too', disabled: collections.length === 0 }]}
        onChange={v => edit(e => {
          // A cascade delete is an event on deleting without steps (its own default of on).
          if (v === 'cascade') { delete e.steps; delete e.on; delete e.properties; e.cascadeDelete = collections[0]; }
          else { delete e.cascadeDelete; e.on = 'deleting'; e.steps = []; }
        })} />
      <ExpressionField key={`condition:${String(event.condition ?? '')}`} label="Runs only while (expression on the object)"
        value={String(event.condition ?? '')} names={entity.members.map(m => m.name).concat('session')} placeholder="e.g. Number == null"
        onChange={v => edit(e => set(e, ['condition'], v))} />
      {cascade
        ? <Paper withBorder p="sm">
            <Select size="xs" label="When an object is deleted, delete the objects of" data={collections} allowDeselect={false}
              value={String(event.cascadeDelete ?? '') || null} onChange={v => v && edit(e => { e.cascadeDelete = v; })} />
            <Text size="xs" c="dimmed" mt={4}>Their events and rules run as well.</Text>
          </Paper>
        : <>
            <Group grow align="flex-start">
              <Select size="xs" label="On" allowDeselect={false} data={Object.entries(ON_TEXT).map(([value, label]) => ({ value, label }))} value={on || null}
                onChange={v => v && edit(e => { e.on = v; if (v !== 'saving') delete e.properties; })} />
              {on === 'saving' && (
                <MultiSelect size="xs" label="Only when one of these changed (always for a new object)" searchable placeholder="any change"
                  data={entity.members.filter(m => m.kind === 'property' || m.kind === 'reference').map(m => m.name)}
                  value={(event.properties as string[] | undefined) ?? []} onChange={v => edit(e => set(e, ['properties'], v.length ? v : undefined))} />
              )}
            </Group>
            <StepBuilder steps={stepsOf(event)} kinds={EVENT_KINDS} entity={entity} entities={entities} languages={languages}
              onChange={step => edit(e => { const steps = structuredClone(stepsOf(e)); step(steps); e.steps = steps; })} />
            {stepsOf(event).length === 0 && <Text size="xs" c="red.7">An event needs at least one step.</Text>}
          </>}
    </Stack>
  );
}
