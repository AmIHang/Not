// A class's known objects: those the server creates when it starts if they are missing. Those of lower layers are shown
// (nobody overrides them), the file's own ones are edited here. A value is in the key (the object is found by it) or not.
import { useState } from 'react';
import { Badge, Button, Group, MultiSelect, Paper, Stack, Text, Title } from '@mantine/core';
import { AddNamed } from './AddButton';
import type { UiEntity, UiMember, YamlObject } from './api';
import { LocalizedField, show, ValueField } from './uiFields';
import { entriesOf, get, isObject, set } from './uiState';

const NUMBERS = ['Byte', 'Short', 'Int', 'Long', 'Float', 'Double', 'Decimal'];

/** The name of one that code never asks for: it is created, but gets no field. Any number may have it. */
const UNNAMED = '#';

const keyOf = (known: YamlObject) => (isObject(known.key) ? known.key : {});
const summary = (known: YamlObject) => Object.values(keyOf(known)).map(show).filter(v => v).join(' · ');

/** The ShortNames of a class's known objects, of lower layers and this one. */
const shortNames = (entity: UiEntity | undefined) => [...new Set([...entriesOf(entity?.below, 'knowns'), ...entriesOf(entity?.own ?? undefined, 'knowns')]
  .map(k => show(get(k.entry, ['key', 'ShortName']))).filter(n => n))];

/** entities: with what the file sets now, also unsaved: a reference may name a known object just added. */
export function KnownsEditor({ entity, entities, own, languages, onChange }: {
  entity: UiEntity; entities: UiEntity[]; own: YamlObject | null; languages: string[]; onChange: (step: (own: YamlObject) => void) => void;
}) {
  const below = entriesOf(entity.below, 'knowns');
  const mine = entriesOf(own ?? undefined, 'knowns');
  const rows = [...below.map((b, i) => ({ ...b, row: `below${i}`, at: i, own: false })), ...mine.map((m, i) => ({ ...m, row: `own${i}`, at: i, own: true }))];
  // By place, not by name: several may be unnamed.
  const [chosen, setChosen] = useState<string | null>(rows[0]?.row ?? null);
  const row = rows.find(r => r.row === chosen);
  const members = entity.members.filter(m => m.kind === 'property' || m.kind === 'reference');

  const put = (at: number, entry: YamlObject | undefined) => onChange(o => {
    const list = entriesOf(o, 'knowns').map(k => k.entry);
    if (entry === undefined) list.splice(at, 1);
    else list[at] = entry;
    set(o, ['knowns'], list.length ? list : undefined);
  });
  const add = (name: string) => {
    // Found by its ShortName; a class without one (e.g. what links two others) by its references.
    const references = members.filter(m => m.kind === 'reference').map(m => m.name);
    const key = members.some(m => m.name === 'ShortName') ? { ShortName: name === UNNAMED ? '' : name } : Object.fromEntries((references.length ? references : members.slice(0, 1).map(m => m.name)).map(n => [n, '']));
    put(mine.length, { name, key });
    setChosen(`own${mine.length}`);
  };

  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list" style={{ width: 280 }}>
        {/* Names are the file's: they become fields of the layer's class, so other entities' count too. */}
        <Group mb="xs"><AddNamed label="Add known object" placeholder="Name, or # for none" wildcard={UNNAMED} taken={[...rows.map(r => r.id), ...entities.flatMap(e => entriesOf(e.own ?? undefined, 'knowns').map(k => k.id))]} onAdd={add} /></Group>
        {rows.map(r => (
          <div key={r.row} className={`rl-row${chosen === r.row ? ' rl-chosen' : ''}`} onClick={() => setChosen(r.row)}>
            <Group gap={4} wrap="nowrap" justify="space-between">
              <Text size="sm" fw={500} truncate>{r.id}</Text>
              {r.own && <span className="ui-set-dot" />}
            </Group>
            <Text size="xs" c="dimmed" truncate>{summary(r.entry)}</Text>
          </div>
        ))}
        {rows.length === 0 && <Text size="xs" c="dimmed" p="xs">No known objects yet.</Text>}
        <Text size="xs" c="dimmed" p="xs">The server creates missing ones when it starts after the next build, and never changes existing ones. Those declared in code are not listed.</Text>
      </Stack>
      {row && (
        <Stack key={row.row} gap="sm" style={{ flex: 1, minWidth: 0 }}>
          <Group justify="space-between">
            <Title order={5}>{row.id}</Title>
            {row.own
              ? <Button size="compact-xs" color="red" variant="light" onClick={() => { put(row.at, undefined); setChosen(null); }}>Delete</Button>
              : <Badge variant="light" color="gray">From a lower layer</Badge>}
          </Group>
          {row.id === UNNAMED && <Text size="xs" c="dimmed">It is created like the others, but the layer's class in C# has no field for it.</Text>}
          <fieldset disabled={!row.own} style={{ border: 0, padding: 0, margin: 0, minWidth: 0 }}>
            <KnownForm known={row.entry} members={members} entities={entities} languages={languages} onChange={next => put(row.at, next)} />
          </fieldset>
        </Stack>
      )}
    </div>
  );
}

function KnownForm({ known, members, entities, languages, onChange }: {
  known: YamlObject; members: UiMember[]; entities: UiEntity[]; languages: string[]; onChange: (known: YamlObject) => void;
}) {
  const edit = (step: (k: YamlObject) => void) => { const next = structuredClone(known); step(next); onChange(next); };
  const key = Object.keys(keyOf(known));
  const others = members.filter(m => !key.includes(m.name));

  const field = (m: UiMember, part: 'key' | 'values') => {
    const path = [part, m.name];
    // A feature of the key stays in it when it is emptied, until it gets another value.
    const change = (step: (k: YamlObject) => void) => edit(k => { step(k); if (part === 'key' && get(k, path) === undefined) set(k, path, ''); });
    if (m.type === 'LocalizedString')
      return <LocalizedField key={m.name} label={m.name} languages={languages} value={get(known, path)} onChange={step => change(k => set(k, path, step(get(k, path))))} />;
    const props = { label: m.name, own: known, below: {}, path, onChange: change };
    if (m.kind === 'reference')
      return <ValueField key={m.name} {...props} label={`${m.name} (ShortName of a known ${m.type?.split('.').pop()})`} kind="suggest" data={shortNames(entities.find(e => e.fullName === m.type))} />;
    return <ValueField key={m.name} {...props} kind={m.type === 'Bool' ? 'bool' : NUMBERS.includes(m.type ?? '') ? 'number' : 'text'} />;
  };

  return (
    <Stack gap="sm">
      <Paper withBorder p="sm">
        <Stack gap={6}>
          <MultiSelect size="xs" label="Found by" searchable value={key} data={members.filter(m => m.type !== 'LocalizedString').map(m => m.name)}
            onChange={names => edit(k => {
              const all: YamlObject = { ...(isObject(k.values) ? k.values : {}), ...keyOf(k) };
              const rest = Object.fromEntries(Object.entries(all).filter(([n, v]) => !names.includes(n) && v !== ''));
              k.key = Object.fromEntries(names.map(n => [n, all[n] ?? '']));
              set(k, ['values'], Object.keys(rest).length ? rest : undefined);
            })} />
          {members.filter(m => key.includes(m.name)).map(m => field(m, 'key'))}
        </Stack>
      </Paper>
      {others.length > 0 && (
        <Paper withBorder p="sm">
          <Text size="xs" fw={600} c="dimmed" mb={6}>A NEW OBJECT ALSO GETS</Text>
          <Stack gap={6}>{others.map(m => field(m, 'values'))}</Stack>
        </Paper>
      )}
    </Stack>
  );
}
