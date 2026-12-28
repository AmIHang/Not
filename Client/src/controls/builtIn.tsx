// The built-in controls, on Mantine. A project's own controls are registered next to them (see registerControl).
import { useEffect, useState } from 'react';
import { Checkbox, NumberInput, Select, Text, Textarea, TextInput, Input } from '@mantine/core';
import { DateInput, DateTimePicker, TimeInput } from '@mantine/dates';
import { useDebouncedValue } from '@mantine/hooks';
import dayjs from 'dayjs';
import { api, getLanguage, isReference, type Reference, type Translations, type Value } from '../api';
import { registerControl, type ControlProps } from '../registry';
import { ColorField } from './ColorField';
import { TranslationsField } from './TranslationsField';
import { display } from '../display';

const common = (p: ControlProps) => ({
  label: p.label,
  description: p.mode === 'form' ? p.field.description : undefined,
  error: p.error,
  required: p.mode === 'form' && p.field.required,
  readOnly: p.readOnly,
});

const isTranslations = (v: Value): v is Translations => v !== null && typeof v === 'object' && !isReference(v);

/** Whether a text control edits a localized text in several languages (the server sends those only in forms). */
const translates = (p: ControlProps) => p.mode === 'form' && !!p.field.languages && isTranslations(p.value);

function TextControl(p: ControlProps) {
  if (translates(p)) return <TranslationsControl {...p} multiline={false} />;
  return <TextInput {...common(p)} value={(p.value as string | null) ?? ''} maxLength={p.field.maxLength}
    onChange={e => p.onChange(e.currentTarget.value === '' && p.mode === 'filter' ? null : e.currentTarget.value)} />;
}

function MultilineControl(p: ControlProps) {
  if (translates(p)) return <TranslationsControl {...p} multiline />;
  return <Textarea {...common(p)} autosize minRows={2} value={(p.value as string | null) ?? ''} maxLength={p.field.maxLength}
    onChange={e => p.onChange(e.currentTarget.value)} />;
}

/** A localized text in several languages, starting with the UI language if it is kept. */
function TranslationsControl({ multiline, ...p }: ControlProps & { multiline: boolean }) {
  return <TranslationsField {...common(p)} multiline={multiline} languages={p.field.languages!} language={getLanguage()}
    maxLength={p.field.maxLength} values={p.value as Translations} onChange={p.onChange} />;
}

function NumberControl(p: ControlProps) {
  return <NumberInput {...common(p)} value={(p.value as number | null) ?? ''} allowDecimal={p.field.type === 'number'}
    onChange={v => p.onChange(v === '' ? null : Number(v))} />;
}

function CheckboxControl(p: ControlProps) {
  // As a filter, a checkbox would always filter; a choice of yes, no or any does not.
  if (p.mode === 'filter')
    return <Select {...common(p)} clearable value={p.value === null || p.value === undefined ? null : String(p.value)}
      data={[{ value: 'true', label: '✓' }, { value: 'false', label: '✗' }]} onChange={v => p.onChange(v === null ? null : v === 'true')} />;
  return <Input.Wrapper {...common(p)}>
    <Checkbox checked={p.value === true} disabled={p.readOnly} onChange={e => p.onChange(e.currentTarget.checked)} mt={4} />
  </Input.Wrapper>;
}

/** dateMode: "date", "time" or "dateTime" (default). The server takes and gives ISO local times. */
function DateControl(p: ControlProps) {
  const mode = p.field.style.dateMode ?? 'dateTime';
  const value = typeof p.value === 'string' && p.value !== '' ? dayjs(p.value) : null;
  const send = (v: string | null, format: string) => p.onChange(v ? dayjs(v).format(format) : null);
  if (mode === 'time')
    return <TimeInput {...common(p)} value={value?.format('HH:mm') ?? ''}
      onChange={e => p.onChange(e.currentTarget.value ? `${(value ?? dayjs('2000-01-01')).format('YYYY-MM-DD')}T${e.currentTarget.value}:00` : null)} />;
  if (mode === 'date')
    return <DateInput {...common(p)} clearable valueFormat="L" value={value?.format('YYYY-MM-DD') ?? null}
      onChange={v => send(v, 'YYYY-MM-DDT00:00:00')} />;
  return <DateTimePicker {...common(p)} clearable valueFormat="L LT" value={value?.format('YYYY-MM-DD HH:mm:ss') ?? null}
    onChange={v => send(v, 'YYYY-MM-DDTHH:mm:ss')} />;
}

/** A text property that holds a colour, as #rrggbb. */
function ColorControl(p: ControlProps) {
  return <ColorField {...common(p)} pickerLabel={p.label ?? p.field.name} value={(p.value as string | null) ?? ''}
    onChange={hex => p.onChange(hex === '' ? null : hex)} />;
}

/** A value feature with fixed items. */
function SelectControl(p: ControlProps) {
  return <Select {...common(p)} clearable={!p.field.required || p.mode === 'filter'} data={p.field.items ?? []}
    value={(p.value as string | null) ?? null} onChange={v => p.onChange(v)} />;
}

/** Read-only text, e.g. for a computed value. */
function LabelControl(p: ControlProps) {
  return <Input.Wrapper {...common(p)}>
    <Text size="sm" mt={4}>{display(p.value, p.field) || '—'}</Text>
  </Input.Wrapper>;
}

/**
 * A reference: the server finds the choices (its lookup's filter, text filter and list), so even large tables only
 * send the first matches. Typing searches when the lookup has a text filter.
 */
function LookupControl(p: ControlProps) {
  const current = p.value as Reference | null;
  const [search, setSearch] = useState('');
  const [debounced] = useDebouncedValue(search, 250);
  const [searchable, setSearchable] = useState(false);
  const [options, setOptions] = useState<{ value: string; label: string }[]>([]);
  const [loaded, setLoaded] = useState(false);

  useEffect(() => {
    if (p.readOnly || !loaded) return;
    let cancelled = false;
    const q = searchable && debounced !== (current?.text ?? '') ? debounced : undefined;
    api.choices(p.owner.entity, p.field.name, { lookup: p.owner.lookup, oid: p.owner.oid, q, take: 20 })
      .then(choices => {
        if (cancelled || !('lookup' in choices)) return;
        setSearchable(choices.searchable);
        setOptions(choices.items.map(row => ({ value: String(row.oid), label: row.text })));
      })
      .catch(() => !cancelled && setOptions([]));
    return () => { cancelled = true; };
  }, [debounced, loaded, searchable, p.owner.entity, p.owner.lookup, p.field.name, p.readOnly, current?.text]);

  const data = current && !options.some(o => o.value === String(current.oid))
    ? [{ value: String(current.oid), label: current.text }, ...options]
    : options;
  return <Select {...common(p)} data={data} value={current ? String(current.oid) : null}
    searchable searchValue={search} onSearchChange={setSearch} filter={({ options }) => options}
    clearable={!p.field.required || p.mode === 'filter'} nothingFoundMessage="—"
    onDropdownOpen={() => setLoaded(true)}
    onChange={(v, option) => p.onChange(v ? { entity: p.field.target ?? '', oid: Number(v), text: option?.label ?? "" } : null)} />;
}

registerControl('text', TextControl);
registerControl('multiline', MultilineControl);
registerControl('number', NumberControl);
registerControl('checkbox', CheckboxControl);
registerControl('date', DateControl);
registerControl('color', ColorControl);
registerControl('select', SelectControl);
// A dropdown chooses objects for a reference and items for a value feature.
registerControl('dropdown', p => (p.field.type === 'reference' ? <LookupControl {...p} /> : <SelectControl {...p} />));
registerControl('label', LabelControl);
registerControl('lookup', LookupControl);
// Names used by control-source in UI files for the same built-in controls.
registerControl('TextBox', TextControl);
registerControl('Label', LabelControl);
registerControl('DatePicker', DateControl);
registerControl('ColorPicker', ColorControl);
