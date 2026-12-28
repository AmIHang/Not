// The fields of the UI editors: a value as the layer's file sets it, or as it is below (the placeholder).
import { useEffect, useState } from 'react';
import { Autocomplete, Badge, Button, Group, NumberInput, Select, Text, Textarea, TextInput, Tooltip } from '@mantine/core';
import { TranslationsField, type TranslationsFieldProps } from '../../../../Client/src/controls/TranslationsField';
import type { Yaml, YamlObject } from './api';
import { effective, get, isObject, set, textOf, withText } from './uiState';

// ── Fields: what the file sets, or what it starts from ────────────────────────

/** Where a value comes from: set in this layer's file (with a button that removes it), or from below. */
export function Origin({ here, below, onReset }: { here: boolean; below: Yaml | undefined; onReset: () => void }) {
  if (here) return (
    <Tooltip label={below === undefined ? 'Set here; remove it' : 'Set here; remove it to show what it starts from'}>
      <Badge size="xs" variant="light" color="blue" style={{ cursor: 'pointer', flexShrink: 0 }} rightSection="✕" onClick={onReset}>here</Badge>
    </Tooltip>
  );
  return below === undefined ? null : <Badge size="xs" variant="transparent" color="gray" px={0} style={{ flexShrink: 0 }}>inherited</Badge>;
}

export interface FieldProps { own: YamlObject | null; below: YamlObject; path: string[]; onChange: (step: (own: YamlObject) => void) => void }

export const show = (v: Yaml | undefined) => (v === undefined || v === null ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v));

/** What a language is called: the default text (code "") as in the apps, the others by their code. */
export const languageTitle = (code: string) => (code === '' ? 'Default' : code.toUpperCase());

/** The text a text value refers to ({ ref: Entity/Name }), if it does. */
const refOf = (value: Yaml | undefined) => (isObject(value) && typeof value.ref === 'string' ? value.ref : null);

/**
 * The control the apps edit a localized text with, on a text of the file; a change counts once the field is left. A
 * reference to another text counts instead of texts, so it is shown alone; without it, texts can be written.
 */
export function LocalizedField({ languages, value, below, onChange, ...field }: {
  languages: string[]; value: Yaml | undefined; below?: Yaml;
  /** Gets the change, not the new value: what it is made to may start as a copy of what is below. */
  onChange: (step: (value: Yaml | undefined) => Yaml | undefined) => void;
} & Pick<TranslationsFieldProps, 'label' | 'badge' | 'aria-label' | 'language'>) {
  const textsOf = (v: Yaml | undefined) => Object.fromEntries(languages.map(l => [l, textOf(v, l) ?? '']));
  const saved = textsOf(value);
  const [draft, setDraft] = useState(saved);
  useEffect(() => setDraft(saved), [JSON.stringify(saved)]);
  const leave = () => {
    const changed = languages.filter(l => draft[l] !== saved[l]);
    if (changed.length) onChange(v => changed.reduce((texts, l) => withText(texts, l, draft[l]), v));
  };
  const ref = refOf(value);
  if (ref !== null) return (
    <TextInput key={ref} size="xs" label={<Group gap={6} wrap="nowrap"><span>{field.label}</span>{field.badge}</Group>} leftSection={<Text size="xs" c="dimmed">ref</Text>}
      defaultValue={ref} onBlur={e => { const v = e.currentTarget.value.trim(); if (v !== ref) onChange(() => (v ? { ref: v } : undefined)); }} />
  );
  return <TranslationsField {...field} size="xs" languages={languages.map(code => ({ code, title: languageTitle(code) }))}
    values={draft} inherited={textsOf(below)} onChange={setDraft} onBlur={leave} />;
}

/** A text in every language: the file's texts, what it starts from as the placeholder. */
export function TextsField({ label, languages, own, below, path, onChange }: FieldProps & { label: string; languages: string[] }) {
  const e = effective(own, below, path);
  return <LocalizedField label={label} badge={<Origin here={e.here} below={e.below} onReset={() => onChange(o => set(o, path, undefined))} />}
    languages={languages} value={get(own ?? undefined, path)} below={e.below} onChange={step => onChange(o => set(o, path, step(get(o, path))))} />;
}

/** A value of a style or field: a choice, free text or a number; empty: not set here. */
export function ValueField({ label, kind, data, own, below, path, onChange }: FieldProps & { label: string; kind: 'select' | 'text' | 'textarea' | 'number' | 'bool' | 'suggest'; data?: string[] }) {
  const e = effective(own, below, path);
  const mine = get(own ?? undefined, path);
  const put = (v: Yaml | undefined) => onChange(o => set(o, path, v));
  // The badge stays beside the label, also one that takes two lines; rows of fields align at the bottom, so their inputs line up.
  const head = <Group gap={6} wrap="nowrap"><span>{label}</span><Origin here={e.here} below={e.below} onReset={() => put(undefined)} /></Group>;
  const placeholder = show(e.below);
  switch (kind) {
    case 'select':
      return <Select size="xs" label={head} data={data ?? []} placeholder={placeholder} clearable searchable value={mine == null ? null : String(mine)} onChange={v => put(v ?? undefined)} />;
    case 'suggest':
      return <Autocomplete key={show(mine)} size="xs" label={head} data={data ?? []} placeholder={placeholder} defaultValue={mine == null ? '' : String(mine)}
        onBlur={ev => { const v = ev.currentTarget.value.trim(); if (v !== (mine == null ? '' : String(mine))) put(v || undefined); }} />;
    case 'textarea':
      return <Textarea key={show(mine)} size="xs" label={head} placeholder={placeholder} autosize minRows={2} ff="monospace" defaultValue={mine == null ? '' : show(mine)}
        onBlur={ev => { const v = ev.currentTarget.value; if (v !== (mine == null ? '' : show(mine))) put(v === '' ? undefined : v); }} />;
    case 'number':
      return <NumberInput size="xs" label={head} placeholder={placeholder} value={typeof mine === 'number' ? mine : ''} onChange={v => put(typeof v === 'number' ? v : undefined)} />;
    case 'bool':
      return <Select size="xs" label={head} placeholder={placeholder || 'no'} clearable data={['true', 'false']} value={mine == null ? null : String(mine)}
        onChange={v => put(v == null ? undefined : v === 'true')} />;
    default:
      return <TextInput key={show(mine)} size="xs" label={head} placeholder={placeholder} defaultValue={mine == null ? '' : show(mine)}
        onBlur={ev => { const v = ev.currentTarget.value; if (v !== (mine == null ? '' : show(mine))) put(v === '' ? undefined : v); }} />;
  }
}

/** Style keys the editor has no field for: key and value (a value in JSON, or plain text). */
export function OtherStyles({ own, below, path, known, onChange }: FieldProps & { known: string[] }) {
  const [key, setKey] = useState('');
  const keys = [...new Set([...Object.keys((get(below, path) as YamlObject) ?? {}), ...Object.keys((get(own ?? undefined, path) as YamlObject) ?? {})])]
    .filter(k => !known.includes(k)).sort();
  const parse = (text: string): Yaml => { try { return JSON.parse(text) as Yaml; } catch { return text; } };
  return (
    <div>
      <Text size="sm" fw={500} mb={4}>Other styles</Text>
      {keys.length === 0 && <Text size="xs" c="dimmed">None.</Text>}
      {keys.map(k => {
        const e = effective(own, below, [...path, k]);
        return (
          <Group key={k} gap="xs" wrap="nowrap" mb={4}>
            <Text size="xs" ff="monospace" w={150}>{k}</Text>
            <TextInput key={show(get(own ?? undefined, [...path, k]))} size="xs" style={{ flex: 1 }} placeholder={show(e.below)} defaultValue={e.here ? show(get(own ?? undefined, [...path, k])) : ''}
              onBlur={ev => { const v = ev.currentTarget.value; onChange(o => set(o, [...path, k], v === '' ? undefined : parse(v))); }} />
            <Origin here={e.here} below={e.below} onReset={() => onChange(o => set(o, [...path, k], undefined))} />
          </Group>
        );
      })}
      <Group gap="xs" mt={4}>
        <TextInput size="xs" placeholder="New style key" value={key} onChange={e => setKey(e.currentTarget.value)} />
        <Button size="xs" variant="light" disabled={!key.trim() || keys.includes(key) || known.includes(key)}
          onClick={() => { onChange(o => set(o, [...path, key.trim()], '')); setKey(''); }}>Add</Button>
      </Group>
    </div>
  );
}

// ── Expressions and messages (rules, workflow steps) ──────────────────────────

/**
 * An expression: free text, with the names it may use below it to put in where the cursor is (the entity's features,
 * the variables of earlier steps, context and session).
 */
export function ExpressionField({ label, value, names, placeholder, area, onChange }: {
  label: string; value: string; names: string[]; placeholder?: string; area?: boolean; onChange: (value: string | undefined) => void;
}) {
  const [text, setText] = useState(value);
  const [at, setAt] = useState<number | null>(null);
  const commit = (v: string) => { if (v !== value) onChange(v.trim() === '' ? undefined : v); };
  const insert = (name: string) => {
    const pos = at ?? text.length;
    const next = text.slice(0, pos) + name + text.slice(pos);
    setText(next);
    setAt(pos + name.length);
    commit(next);
  };
  const common = {
    size: 'xs' as const, label, placeholder, value: text, ff: 'monospace',
    onChange: (e: { currentTarget: { value: string; selectionStart: number | null } }) => { setText(e.currentTarget.value); setAt(e.currentTarget.selectionStart); },
    onSelect: (e: { currentTarget: { selectionStart: number | null } }) => setAt(e.currentTarget.selectionStart),
    onBlur: () => commit(text),
  };
  return (
    <div>
      {area ? <Textarea {...common} autosize minRows={2} /> : <TextInput {...common} />}
      {names.length > 0 && (
        <Group gap={4} mt={4}>
          {names.map(n => (
            <Badge key={n} size="xs" variant="light" color="gray" style={{ cursor: 'pointer', textTransform: 'none' }}
              onMouseDown={e => { e.preventDefault(); insert(n); }}>{n}</Badge>
          ))}
        </Group>
      )}
    </div>
  );
}

/**
 * A message: a text of the entity (a reference, Entity/Name), or texts written here in every language; empty: the
 * default message. Placeholders {0}, {1}, ... take the values of the arguments.
 */
export function MessageField({ label, value, entity, texts, languages, hint, onChange }: {
  label: string; value: Yaml | undefined; entity: string; texts: string[]; languages: string[]; hint?: string;
  onChange: (value: Yaml | undefined) => void;
}) {
  const ref = refOf(value);
  const short = entity.split('.').pop();
  return (
    <div>
      <Group gap={6} mb={4}>
        <Text size="sm" fw={500}>{label}</Text>
        {hint && <Text size="xs" c="dimmed">{hint}</Text>}
      </Group>
      <Select size="xs" mb={6} clearable placeholder="A text of the entity (else written here)" data={texts.map(t => ({ value: `${short}/${t}`, label: t }))}
        value={ref} onChange={v => onChange(v ? { ref: v } : undefined)} />
      {!ref && <LocalizedField aria-label={label} languages={languages} value={value} onChange={step => onChange(step(value))} />}
    </div>
  );
}
