// An entity's rules: those it gets from below (lower layers, its base entities) and those the layer's rule file sets.
// A rule of below can be switched off, or overridden by one of the same name; the file's own ones are edited here.
import { useState, type ReactNode } from 'react';
import {
  ActionIcon, Badge, Button, Group, MultiSelect, Switch, NumberInput, Paper, Select, Stack, TagsInput, Text, Textarea, TextInput, Title, Tooltip,
} from '@mantine/core';
import type { UiEntity, Yaml, YamlObject } from './api';
import { acts, entriesOf, get, isObject, RULE_KINDS, set, textOf, withText } from './uiState';

type Kind = (typeof RULE_KINDS)[number];

const KIND_TEXT: Record<Kind, string> = {
  unique: 'Unique: no other object has the same values', required: 'Required: has a value', range: 'Range: between min and max',
  length: 'Length: of a text', regex: 'Format: matches a pattern', noCycle: 'No cycle: a reference never comes back',
  emptyOnDelete: 'Empty on delete: a collection must be empty', expression: 'Expression: must be true', fail: 'Fail: true breaks the rule',
};

const kindOf = (rule: YamlObject): Kind | undefined => RULE_KINDS.find(k => rule[k] !== undefined);
const str = (v: Yaml | undefined) => (v === undefined || v === null ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v));

/** What a rule says, in a few words. */
function summary(rule: YamlObject): string {
  const kind = kindOf(rule);
  if (!kind) return rule.group ? 'a group of rules' : 'switches the rule';
  const v = rule[kind];
  if (kind === 'unique') return `unique: ${(Array.isArray(v) ? v : []).join(', ')}`;
  if (kind === 'range' || kind === 'length')
    return `${kind}: ${str(get(v, ['feature']))}${get(v, ['min']) != null ? ` ≥ ${str(get(v, ['min']))}` : ''}${get(v, ['max']) != null ? ` ≤ ${str(get(v, ['max']))}` : ''}`;
  if (kind === 'regex') return `format: ${str(get(v, ['feature']))} ~ ${str(get(v, ['pattern']))}`;
  return `${kind}: ${str(v)}`;
}

/** A row of the list: the rule below, the file's entry for it, or both. */
interface Row { id: string; below?: YamlObject; own?: YamlObject }

export function RulesEditor({ entity, own, languages, origin, onChange }: {
  entity: UiEntity; own: YamlObject | null; languages: string[]; origin: (unit: string) => ReactNode;
  onChange: (step: (own: YamlObject) => void) => void;
}) {
  const below = entriesOf(entity.below, 'rules');
  const mine = entriesOf(own ?? undefined, 'rules');
  const rows: Row[] = [
    ...below.map(b => ({ id: b.id, below: b.entry, own: mine.find(m => m.id === b.id)?.entry })),
    ...mine.filter(m => !below.some(b => b.id === m.id)).map(m => ({ id: m.id, own: m.entry })),
  ];
  const [chosen, setChosen] = useState<string | null>(rows[0]?.id ?? null);
  const [newKind, setNewKind] = useState<Kind | null>(null);
  const row = rows.find(r => r.id === chosen);

  /** Changes the file's list of rules: a step on it (an empty list goes). */
  const editList = (step: (rules: YamlObject[]) => void) => onChange(o => {
    const rules = (Array.isArray(o.rules) ? o.rules.filter(isObject) : []) as YamlObject[];
    step(rules);
    set(o, ['rules'], rules.length ? rules : undefined);
  });
  const indexOf = (rules: YamlObject[], id: string) => rules.findIndex(r => entriesOf({ rules: [r] }, 'rules')[0]?.id === id);
  const put = (id: string, entry: YamlObject | undefined) => editList(rules => {
    const i = indexOf(rules, id);
    if (entry === undefined) { if (i >= 0) rules.splice(i, 1); }
    else if (i >= 0) rules[i] = entry;
    else rules.push(entry);
  });

  const add = (kind: Kind) => {
    const property = entity.members.find(m => m.kind === 'property')?.name ?? '';
    const template: Record<Kind, Yaml> = {
      unique: [property], required: property, range: { feature: property }, length: { feature: property, min: 1 },
      regex: { feature: property, pattern: '^.*$' }, noCycle: entity.members.find(m => m.kind === 'reference')?.name ?? '',
      emptyOnDelete: entity.members.find(m => m.kind === 'collection')?.name ?? '', expression: 'true', fail: 'false',
    };
    let name = kind[0].toUpperCase() + kind.slice(1);
    for (let i = 2; rows.some(r => r.id === name); i++) name = `${kind[0].toUpperCase()}${kind.slice(1)}${i}`;
    // A rule of the designer always has a name: changing its features keeps it the same rule.
    put(name, { name, [kind]: template[kind] });
    setChosen(name);
    setNewKind(null);
  };

  const status = (r: Row) => {
    const switched = r.own && !acts('rules', r.own);
    const enabled = (switched ? r.own!.enabled : (r.own ?? r.below)?.enabled) !== false;
    return { switched, enabled, replaced: !!r.own && !switched && !!r.below };
  };

  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list" style={{ width: 280 }}>
        {rows.map(r => {
          const s = status(r);
          const rule = r.own && !s.switched ? r.own : r.below ?? r.own!;
          const scope = str(r.below?.scope);
          return (
            <div key={r.id} className={`rl-row${chosen === r.id ? ' rl-chosen' : ''}${s.enabled ? '' : ' rl-off'}`} onClick={() => setChosen(r.id)}>
              <Group gap={4} wrap="nowrap" justify="space-between">
                <Text size="sm" fw={500} truncate>{r.id}</Text>
                <Group gap={2} wrap="nowrap">
                  {rule.severity === 'warning' && <Badge size="xs" color="yellow" variant="light">warning</Badge>}
                  {!s.enabled && <Badge size="xs" color="gray" variant="filled">off</Badge>}
                  {r.own && <span className={r.below ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />}
                </Group>
              </Group>
              <Text size="xs" c="dimmed" truncate>{summary(rule)}{scope && scope !== entity.fullName ? ` · of ${scope.split('.').pop()}` : ''}</Text>
            </div>
          );
        })}
        {rows.length === 0 && <Text size="xs" c="dimmed" p="xs">No rules yet.</Text>}
        <Group gap={4} mt="xs" wrap="nowrap">
          <Select size="xs" placeholder="New rule…" style={{ flex: 1 }} value={newKind} data={RULE_KINDS.map(k => ({ value: k, label: k }))}
            onChange={v => setNewKind((v as Kind) ?? null)} />
          <ActionIcon size="md" variant="light" disabled={!newKind} title="Add the rule" onClick={() => newKind && add(newKind)}>+</ActionIcon>
        </Group>
      </Stack>
      {row && (() => {
        const s = status(row);
        const editable = row.own && !s.switched ? row.own : null;
        return (
          <Stack key={row.id} gap="sm" style={{ flex: 1, minWidth: 0 }}>
            <Group justify="space-between">
              <Group gap={6}><Title order={5}>{row.id}</Title>{origin(`rules/${row.id}`)}</Group>
              <Group gap={4}>
                {editable && <Switch size="xs" label="Active" checked={editable.enabled !== false} onChange={e => {
                  const next = structuredClone(editable); if (e.currentTarget.checked) delete next.enabled; else next.enabled = false; put(row.id, next);
                }} />}
                {row.below && !row.own && <>
                  <Button size="compact-xs" variant="light" color="gray" onClick={() => put(row.id, { name: row.id, enabled: false })}>Switch off</Button>
                  <Tooltip label="A rule of the same name here replaces the one below">
                    <Button size="compact-xs" variant="light" onClick={() => { const copy = structuredClone(row.below!); delete copy.scope; delete copy.enabled; put(row.id, { ...copy, name: row.id }); }}>Override</Button>
                  </Tooltip>
                </>}
                {row.below && s.switched && <Button size="compact-xs" variant="light" onClick={() => put(row.id, undefined)}>Switch on again</Button>}
                {row.below && s.replaced && <Button size="compact-xs" variant="subtle" onClick={() => put(row.id, undefined)}>Reset to below</Button>}
                {!row.below && <Button size="compact-xs" color="red" variant="light" onClick={() => { put(row.id, undefined); setChosen(null); }}>Delete</Button>}
              </Group>
            </Group>
            {s.switched && <Text size="sm" c="dimmed">Switched off in this layer (and for derived entities, until one switches it on again).</Text>}
            {editable
              ? <RuleForm key={JSON.stringify(editable)} rule={editable} entity={entity} languages={languages} onChange={next => put(row.id, next)} />
              : !s.switched && <RuleView rule={row.below!} />}
          </Stack>
        );
      })()}
    </div>
  );
}

/** A rule of below, read only. */
function RuleView({ rule }: { rule: YamlObject }) {
  return (
    <Paper withBorder p="sm">
      <Stack gap={4}>
        <Text size="sm">{summary(rule)}</Text>
        {Object.entries(rule).filter(([k]) => !RULE_KINDS.includes(k) && k !== 'name' && k !== 'scope').map(([k, v]) => (
          <Text key={k} size="xs" c="dimmed">{k}: {str(v)}</Text>
        ))}
      </Stack>
    </Paper>
  );
}

/** A rule of the file: its kind's fields, then what every rule has. */
function RuleForm({ rule, entity, languages, onChange }: { rule: YamlObject; entity: UiEntity; languages: string[]; onChange: (rule: YamlObject) => void }) {
  const kind = kindOf(rule);
  const change = (step: (r: YamlObject) => void) => { const next = structuredClone(rule); step(next); onChange(next); };
  const value = (path: string[]) => get(rule, path);
  const put = (path: string[], v: Yaml | undefined) => change(r => set(r, path, v === '' ? undefined : v));
  const of = (k: string) => entity.members.filter(m => m.kind === k).map(m => m.name);
  const properties = of('property');
  const texts = Object.keys((get(entity.below, ['texts']) as YamlObject) ?? {});
  const text = (label: string, path: string[], placeholder?: string, area?: boolean) => {
    const props = {
      key: `${path.join('.')}:${str(value(path))}`, size: 'xs' as const, label, placeholder, defaultValue: str(value(path)),
      onBlur: (e: { currentTarget: { value: string } }) => { const v = e.currentTarget.value; if (v !== str(value(path))) put(path, v); },
    };
    return area ? <Textarea {...props} autosize minRows={2} ff="monospace" /> : <TextInput {...props} />;
  };
  const number = (label: string, path: string[]) => (
    <NumberInput size="xs" label={label} value={typeof value(path) === 'number' ? (value(path) as number) : ''} onChange={v => put(path, typeof v === 'number' ? v : undefined)} />
  );
  const [sample, setSample] = useState('');
  const pattern = str(value(['regex', 'pattern']));
  const matches = (() => { try { return new RegExp(pattern).test(sample); } catch { return null; } })();
  const message = value(['text']);
  const ref = isObject(message) && typeof message.ref === 'string' ? message.ref : null;

  return (
    <Stack gap="sm">
      <Paper withBorder p="sm">
        <Text size="xs" fw={600} c="dimmed" mb={6}>{kind ? KIND_TEXT[kind].toUpperCase() : 'GROUP'}</Text>
        <Stack gap={6}>
          {kind === 'unique' && <MultiSelect size="xs" label="Features" searchable data={properties.concat(of('reference'))} value={(value(['unique']) as string[]) ?? []}
            onChange={v => put(['unique'], v)} />}
          {kind === 'required' && <Select size="xs" label="Feature" searchable data={entity.members.map(m => m.name)} value={str(value(['required'])) || null} onChange={v => put(['required'], v ?? undefined)} />}
          {(kind === 'range' || kind === 'length' || kind === 'regex') && (
            <Select size="xs" label="Feature" searchable data={properties} value={str(value([kind, 'feature'])) || null} onChange={v => put([kind, 'feature'], v ?? undefined)} />
          )}
          {kind === 'range' && <Group grow>{text('Min', ['range', 'min'], 'e.g. 0 or 1800-01-01')}{text('Max', ['range', 'max'])}</Group>}
          {kind === 'length' && <Group grow>{number('Min', ['length', 'min'])}{number('Max', ['length', 'max'])}</Group>}
          {kind === 'regex' && <>
            {text('Pattern', ['regex', 'pattern'], "e.g. ^[0-9 +/-]*$")}
            <TextInput size="xs" label="Try it" placeholder="A value to test" value={sample} onChange={e => setSample(e.currentTarget.value)}
              rightSection={sample && <Text size="xs" c={matches === null ? 'red' : matches ? 'green' : 'red'}>{matches === null ? 'bad' : matches ? 'ok' : 'no'}</Text>} />
          </>}
          {kind === 'noCycle' && <Select size="xs" label="Reference" data={of('reference')} value={str(value(['noCycle'])) || null} onChange={v => put(['noCycle'], v ?? undefined)} />}
          {kind === 'emptyOnDelete' && <Select size="xs" label="Collection" data={of('collection')} value={str(value(['emptyOnDelete'])) || null} onChange={v => put(['emptyOnDelete'], v ?? undefined)} />}
          {kind === 'expression' && text('Must be true (expression on the object)', ['expression'], 'e.g. End == null || End >= Start', true)}
          {kind === 'fail' && text('Breaks the rule when true (expression)', ['fail'], 'e.g. Amount < 0', true)}
        </Stack>
      </Paper>
      <Group grow align="flex-start">
        <Select size="xs" label="When" clearable placeholder={kind === 'emptyOnDelete' ? 'delete' : 'save (new and changed)'} data={['save', 'add', 'delete']}
          value={str(value(['when'])) || null} onChange={v => put(['when'], v ?? undefined)} />
        {/* error is the default: chosen, the file needs no severity. */}
        <Select size="xs" label="Severity" allowDeselect={false} data={['error', 'warning']} value={str(value(['severity'])) || 'error'}
          onChange={v => put(['severity'], v === 'error' ? undefined : v ?? undefined)} />
      </Group>
      {text('Holds only where (filter expression)', ['filter'], 'e.g. IsActive')}
      <div>
        <Group gap={6} mb={4}>
          <Text size="sm" fw={500}>Message</Text>
          <Text size="xs" c="dimmed">empty: the kind's own; placeholders {'{0}'}, {'{1}'}, … for the arguments</Text>
        </Group>
        <Select size="xs" mb={6} clearable placeholder="A text of the entity (else written here)" data={texts.map(t => ({ value: `${entity.fullName.split('.').pop()}/${t}`, label: t }))}
          value={ref} onChange={v => put(['text'], v ? { ref: v } : undefined)} />
        {!ref && (
          <Group grow gap="xs">
            {languages.map(culture => (
              <TextInput key={`${culture}:${textOf(message, culture) ?? ''}`} size="xs" leftSection={<Text size="xs" c="dimmed">{culture || '–'}</Text>} leftSectionWidth={30}
                defaultValue={textOf(message, culture) ?? ''}
                onBlur={e => { const v = e.currentTarget.value; if (v !== (textOf(message, culture) ?? '')) put(['text'], withText(message, culture, v)); }} />
            ))}
          </Group>
        )}
      </div>
      <TagsInput size="xs" label="Arguments (expressions, for {0}, {1}, …)" value={(value(['args']) as string[]) ?? []} onChange={v => put(['args'], v.length ? v : undefined)} />
      {(kind === 'expression' || kind === 'fail') && (
        <MultiSelect size="xs" label="Shown at the features (else for the object as a whole)" data={entity.members.map(m => m.name)} value={(value(['features']) as string[]) ?? []}
          onChange={v => put(['features'], v.length ? v : undefined)} />
      )}
    </Stack>
  );
}
