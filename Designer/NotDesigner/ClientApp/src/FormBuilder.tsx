// A form put together by drag and drop: features and parts (sections, tiles, tabs, choose) on a preview that is laid
// out like the client lays the form out; the chosen element's settings beside it.
import { useState, type DragEvent, type ReactNode } from 'react';
import { ActionIcon, Badge, Button, Checkbox, Group, Paper, Select, Stack, Tabs, Text, TextInput, Title, Tooltip } from '@mantine/core';
import type { UiMember, Yaml, YamlObject } from './api';
import { get, isObject, set, textOf } from './uiState';
import { LocalizedField } from './uiFields';

/** An element of a form as the file writes it: { feature }, { section: part }, { tile: part }, { tabs: part } or { choose }. */
type Item = YamlObject;
type Kind = 'feature' | 'section' | 'tile' | 'tabs' | 'choose';
const PARTS: Kind[] = ['section', 'tile', 'tabs'];

export const kindOf = (item: Item): Kind => (['feature', 'section', 'tile', 'tabs', 'choose'] as Kind[]).find(k => k in item) ?? 'feature';
const partOf = (item: Item) => (item[kindOf(item)] ?? {}) as YamlObject;
const itemsOf = (value: Yaml | undefined): Item[] => (Array.isArray(value) ? value.filter(isObject) : []);

/** A list of items: the form's (no steps), or one inside an item: its index and slot (items, when.0, else). */
type Step = { index: number; slot: string };
type ListAt = Step[];
/** An item: the list it is in and its index there. */
type ItemAt = { list: ListAt; index: number };
const same = (a: ItemAt | null, b: ItemAt | null) => !!a && !!b && JSON.stringify(a) === JSON.stringify(b);

/** The item lists inside an item: a part's items; a choose's when branches and else. */
function slotsOf(item: Item): { slot: string; label: string; items: Item[] }[] {
  const kind = kindOf(item);
  if (PARTS.includes(kind)) return [{ slot: 'items', label: '', items: itemsOf(partOf(item).items) }];
  if (kind !== 'choose') return [];
  const choose = partOf(item);
  const when = Array.isArray(choose.when) ? choose.when.filter(isObject) : [];
  return [
    ...when.map((w, k) => ({ slot: `when.${k}`, label: `when ${String(w.test ?? '')}`, items: itemsOf(w.items) })),
    ...(Array.isArray(choose.else) ? [{ slot: 'else', label: 'else', items: itemsOf(choose.else) }] : []),
  ];
}

/** The items array at a place in the form (a reference into it: changing it changes the form). */
function listAt(form: YamlObject, at: ListAt): Item[] {
  if (!Array.isArray(form.items)) form.items = [];
  let list = form.items as Item[];
  for (const { index, slot } of at) {
    const item = list[index];
    const kind = kindOf(item);
    const part = (item[kind] ??= {}) as YamlObject;
    if (slot === 'items') list = (Array.isArray(part.items) ? part.items : (part.items = [])) as Item[];
    else if (slot === 'else') list = (Array.isArray(part.else) ? part.else : (part.else = [])) as Item[];
    else {
      const when = (part.when as YamlObject[])[Number(slot.split('.')[1])];
      list = (Array.isArray(when.items) ? when.items : (when.items = [])) as Item[];
    }
  }
  return list;
}

/** The kind of the item a list belongs to (null: the form or a choose branch). */
function ownerKind(form: YamlObject, at: ListAt): Kind | null {
  if (at.length === 0) return null;
  const last = at[at.length - 1];
  const item = listAt(form, at.slice(0, -1))[last.index];
  return last.slot === 'items' ? kindOf(item) : null;
}

/** What may go into a list: tabs hold sections, a tile features and sections, the rest anything. */
function allowed(owner: Kind | null, kind: Kind) {
  if (owner === 'tabs') return kind === 'section';
  if (owner === 'tile') return kind === 'feature' || kind === 'section' || kind === 'choose';
  return true;
}

/** Moves an item, or puts a new one, at a place; false if it may not go there (or into itself). */
function place(form: YamlObject, drag: Drag, to: ItemAt): boolean {
  const item = drag.from ? listAt(form, drag.from.list)[drag.from.index] : structuredClone(drag.item!);
  if (!allowed(ownerKind(form, to.list), kindOf(item))) return false;
  let target = structuredClone(to);
  if (drag.from) {
    const from = drag.from;
    // Into itself or one of its own lists: not possible.
    const fromPath = [...from.list, { index: from.index, slot: '' }];
    if (target.list.length >= fromPath.length && fromPath.every((s, i) => i === fromPath.length - 1 ? target.list[i].index === s.index : JSON.stringify(target.list[i]) === JSON.stringify(s)))
      return false;
    listAt(form, from.list).splice(from.index, 1);
    // What comes after the taken item in its list moves up one.
    const depth = from.list.length;
    const sameList = JSON.stringify(target.list.slice(0, depth)) === JSON.stringify(from.list);
    if (sameList && target.list.length === depth && target.index > from.index) target.index--;
    else if (sameList && target.list.length > depth && target.list[depth].index > from.index)
      target = { ...target, list: target.list.map((s, i) => (i === depth ? { ...s, index: s.index - 1 } : s)) };
  }
  listAt(form, target.list).splice(target.index, 0, item);
  return true;
}

/** What is dragged: an item of the form (from), or a new one (item). */
interface Drag { from?: ItemAt; item?: Item }
const DRAG = 'application/x-not-form-item';
let dragging: Drag | null = null;

const NEW: Record<Exclude<Kind, 'feature'>, () => Item> = {
  section: () => ({ section: { name: 'section', items: [] } }),
  tile: () => ({ tile: { name: 'tile', items: [] } }),
  tabs: () => ({ tabs: { name: 'tabs', items: [{ section: { name: 'tab', items: [] } }] } }),
  choose: () => ({ choose: { when: [{ test: 'true', items: [] }], else: [] } }),
};

// ── The builder ───────────────────────────────────────────────────────────────

export function FormBuilder({ form, members, forms, languages, language, titleOf, onChange }: {
  form: YamlObject; members: UiMember[]; forms: string[]; languages: string[]; language: string;
  /** A feature's title as the entity shows it. */
  titleOf: (feature: string) => string;
  /** Changes the form: the file's own copy of it from then on. */
  onChange: (step: (form: YamlObject) => void) => void;
}) {
  const [chosen, setChosen] = useState<ItemAt | null>(null);
  const [over, setOver] = useState<string | null>(null);
  const item = chosen ? listAt(structuredClone(form), chosen.list)[chosen.index] : undefined;
  const placed = new Set<string>();
  const collect = (items: Item[]) => items.forEach(i => { if (kindOf(i) === 'feature') placed.add(String(i.feature)); slotsOf(i).forEach(s => collect(s.items)); });
  collect(itemsOf(form.items));

  const drop = (to: ItemAt) => (e: DragEvent) => {
    e.preventDefault();
    e.stopPropagation();
    setOver(null);
    const drag = dragging;
    dragging = null;
    // Tried on a copy first: a drop where it may not go changes nothing (no undo step, no copy of the form).
    if (!drag || !place(structuredClone(form), drag, to)) return;
    onChange(f => { place(f, drag, to); });
    setChosen(null);
  };

  /** A place between items where a dragged one can go. */
  const Zone = ({ at, vertical }: { at: ItemAt; vertical?: boolean }) => {
    const key = JSON.stringify(at);
    return (
      <div className={`fb-zone${vertical ? ' fb-zone-vertical' : ''}${over === key ? ' fb-zone-over' : ''}`}
        onDragOver={e => { if (e.dataTransfer.types.includes(DRAG)) { e.preventDefault(); e.stopPropagation(); setOver(key); } }}
        onDragLeave={() => setOver(o => (o === key ? null : o))} onDrop={drop(at)} />
    );
  };

  const draggable = (from: ItemAt) => ({
    draggable: true,
    onDragStart: (e: DragEvent) => { e.stopPropagation(); dragging = { from }; e.dataTransfer.setData(DRAG, '1'); e.dataTransfer.effectAllowed = 'move'; },
    onDragEnd: () => { dragging = null; setOver(null); },
  });

  const control = (feature: string) => {
    const m = members.find(x => x.name === feature);
    if (!m) return <div className="fb-input fb-unknown">unknown feature</div>;
    if (m.kind === 'collection') return <div className="fb-table"><div /><div /><div /></div>;
    if (m.type === 'Bool') return <div className="fb-check" />;
    return <div className={`fb-input${m.kind === 'reference' ? ' fb-select' : ''}`}>{m.type === 'DateTime' ? 'dd.mm.yyyy' : ''}</div>;
  };

  /** A list of items laid out as the client does: one below the other, consecutive tiles side by side. */
  const renderList = (items: Item[], list: ListAt): ReactNode => {
    const out: ReactNode[] = [<Zone key="z0" at={{ list, index: 0 }} />];
    for (let i = 0; i < items.length; i++) {
      if (kindOf(items[i]) === 'tile') {
        const row: ReactNode[] = [];
        for (; i < items.length && kindOf(items[i]) === 'tile'; i++) {
          row.push(renderItem(items[i], { list, index: i }));
          row.push(<Zone key={`zt${i + 1}`} at={{ list, index: i + 1 }} vertical />);
        }
        i--;
        out.push(<div key={`row${i}`} className="fb-tiles">{row}</div>);
      } else out.push(renderItem(items[i], { list, index: i }));
      out.push(<Zone key={`z${i + 1}`} at={{ list, index: i + 1 }} />);
    }
    return out;
  };

  const renderItem = (it: Item, at: ItemAt): ReactNode => {
    const kind = kindOf(it);
    const select = (e: React.MouseEvent) => { e.stopPropagation(); setChosen(at); };
    const cls = `fb-item fb-${kind}${same(chosen, at) ? ' fb-chosen' : ''}`;
    const flags = [it['visibility-condition'] ?? partOf(it)['visibility-condition'] ? 'visible if …' : null,
      it['edit-condition'] ?? partOf(it)['edit-condition'] ? 'editable if …' : null, it.edit ? `edit: ${String(it.edit)}` : null].filter(Boolean);
    const key = JSON.stringify(at);
    if (kind === 'feature') {
      const feature = String(it.feature ?? '');
      const placement = get(it, ['style', 'title-placement']);
      const title = textOf(get(it, ['style', 'title']), language) ?? textOf(get(it, ['style', 'title']), '') ?? titleOf(feature);
      return (
        <div key={key} className={cls} onClick={select} {...draggable(at)}>
          <div className={placement === 'left' ? 'fb-field fb-left' : 'fb-field'}>
            {placement !== 'none' && <Text size="xs" fw={500}>{title}</Text>}
            {control(feature)}
          </div>
          {flags.length > 0 && <Group gap={4} mt={2}>{flags.map(f => <Badge key={f} size="xs" variant="light" color="gray">{f}</Badge>)}</Group>}
        </div>
      );
    }
    const part = partOf(it);
    const title = textOf(get(part, ['style', 'title']), language) ?? textOf(get(part, ['style', 'title']), '') ?? String(part.name ?? '');
    const slots = slotsOf(it);
    const inner = (slot: string) => [...at.list, { index: at.index, slot }];
    const body = (() => {
      if (kind === 'tabs')
        return (
          <Tabs defaultValue="0" keepMounted={false}>
            <Tabs.List>{slots[0].items.map((s, t) => <Tabs.Tab key={t} value={String(t)}>{textOf(get(partOf(s), ['style', 'title']), language) ?? String(partOf(s).name ?? `tab ${t + 1}`)}</Tabs.Tab>)}</Tabs.List>
            {/* The tabs' sections themselves are the tabs: each shown with its items, all droppable. */}
            <div className="fb-slot">{renderList(slots[0].items, inner('items'))}</div>
          </Tabs>
        );
      if (kind === 'choose')
        return slots.map(s => (
          <div key={s.slot} className="fb-branch">
            <Text size="xs" c="dimmed" ff="monospace">{s.label}</Text>
            <div className="fb-slot">{renderList(s.items, inner(s.slot))}</div>
          </div>
        ));
      return part.ref ? <Text size="xs" c="dimmed">shows the form {String(part.ref)}</Text> : <div className="fb-slot">{renderList(slots[0].items, inner('items'))}</div>;
    })();
    const element = (
      <div className={cls} onClick={select} {...draggable(at)}>
        <Group gap={6} mb={4}>
          <Text size="xs" c="dimmed" tt="uppercase">{kind}</Text>
          {kind !== 'choose' && <Text size="sm" fw={600}>{title}</Text>}
          {flags.map(f => <Badge key={f} size="xs" variant="light" color="gray">{f}</Badge>)}
        </Group>
        {body}
      </div>
    );
    return kind === 'tile' ? <Paper key={key} withBorder className="fb-tile-paper">{element}</Paper> : <div key={key}>{element}</div>;
  };

  const paletteItem = (label: string, make: () => Item, hint?: string) => (
    <div key={label} className="fb-palette-item" draggable title={hint}
      onDragStart={e => { dragging = { item: make() }; e.dataTransfer.setData(DRAG, '1'); e.dataTransfer.effectAllowed = 'copy'; }}
      onDragEnd={() => { dragging = null; setOver(null); }}>{label}</div>
  );

  return (
    <div className="fb">
      <div className="fb-preview" onClick={() => setChosen(null)}>
        {itemsOf(form.items).length === 0 && <Text size="xs" c="dimmed" mb="xs">Drag features and parts from the right into the form.</Text>}
        {renderList(itemsOf(form.items), [])}
      </div>
      <Stack gap="sm" className="fb-side">
        <div>
          <Text size="xs" fw={600} c="dimmed" mb={4}>PARTS</Text>
          <Group gap={4}>
            {paletteItem('Section', NEW.section, 'Stacked, with a title')}
            {paletteItem('Tile', NEW.tile, 'Next to the tiles beside it')}
            {paletteItem('Tabs', NEW.tabs, 'Its sections are the tabs')}
            {paletteItem('Choose', NEW.choose, 'Shows the items of the first when whose test is true')}
          </Group>
        </div>
        <div>
          <Text size="xs" fw={600} c="dimmed" mb={4}>FEATURES</Text>
          <Group gap={4}>
            {members.map(m => paletteItem(m.name, () => ({ feature: m.name }), placed.has(m.name) ? 'In the form already' : `${m.kind}${m.type ? `: ${m.type}` : ''}`))}
          </Group>
        </div>
        {item && chosen && (
          <ItemSettings key={JSON.stringify(chosen)} item={item} members={members} forms={forms} languages={languages} language={language}
            onChange={step => onChange(f => step(listAt(f, chosen.list)[chosen.index]))}
            onRemove={() => { onChange(f => { listAt(f, chosen.list).splice(chosen.index, 1); }); setChosen(null); }} />
        )}
      </Stack>
    </div>
  );
}

// ── The chosen element's settings ─────────────────────────────────────────────

function ItemSettings({ item, members, forms, languages, language, onChange, onRemove }: {
  item: Item; members: UiMember[]; forms: string[]; languages: string[]; language: string;
  onChange: (step: (item: Item) => void) => void; onRemove: () => void;
}) {
  const kind = kindOf(item);
  // Where the settings are: on a feature item itself, on a part in its section/tile/tabs mapping.
  const base = kind === 'feature' ? [] : [kind];
  const value = (path: string[]) => get(item, [...base, ...path]);
  const put = (path: string[], v: Yaml | undefined) => onChange(i => set(i, [...base, ...path], v === '' ? undefined : v));
  const text = (label: string, path: string[], placeholder?: string) => (
    <TextInput key={`${path.join('.')}:${String(value(path) ?? '')}`} size="xs" label={label} placeholder={placeholder} defaultValue={String(value(path) ?? '')}
      onBlur={e => { const v = e.currentTarget.value.trim(); if (v !== String(value(path) ?? '')) put(path, v); }} />
  );
  const title = (
    <LocalizedField key={language} label="Title here" languages={languages} language={language} value={value(['style', 'title'])}
      onChange={step => put(['style', 'title'], step(value(['style', 'title'])))} />
  );
  return (
    <Paper withBorder p="sm">
      <Group justify="space-between" mb="xs">
        <Title order={6} tt="capitalize">{kind}</Title>
        <Tooltip label={kind === 'feature' ? 'Remove it from the form' : 'Remove it with what is in it'}>
          <Button size="compact-xs" color="red" variant="light" onClick={onRemove}>Remove</Button>
        </Tooltip>
      </Group>
      <Stack gap={6}>
        {kind === 'feature' && <>
          <Select size="xs" label="Feature" searchable allowDeselect={false} data={members.map(m => m.name)} value={String(item.feature ?? '')}
            onChange={v => v && put(['feature'], v)} />
          {title}
          <Select size="xs" label="Title placement" clearable placeholder="top" data={['left', 'none']} value={(value(['style', 'title-placement']) as string) ?? null}
            onChange={v => put(['style', 'title-placement'], v ?? undefined)} />
          <Select size="xs" label="Edit" clearable placeholder="as the feature" data={['none', 'add']} value={(value(['edit']) as string) ?? null}
            onChange={v => put(['edit'], v ?? undefined)} />
          {text('Control here', ['gui'], 'as the feature')}
        </>}
        {PARTS.includes(kind) && <>
          {text('Name', ['name'])}
          {title}
          {kind === 'section' && (
            <Select size="xs" label="Shows the form (instead of its own items)" clearable data={forms} value={(value(['ref']) as string) ?? null}
              onChange={v => put(['ref'], v ?? undefined)} />
          )}
        </>}
        {kind === 'choose' && <Choose item={item} onChange={onChange} />}
        {kind !== 'choose' && <>
          {text(kind === 'feature' ? 'Visible if' : 'Shown if', ['visibility-condition'], 'expression, e.g. IsActive')}
          {text('Editable if', ['edit-condition'], 'expression')}
        </>}
      </Stack>
    </Paper>
  );
}

function Choose({ item, onChange }: { item: Item; onChange: (step: (item: Item) => void) => void }) {
  const choose = (item.choose ?? {}) as YamlObject;
  const when = Array.isArray(choose.when) ? choose.when.filter(isObject) : [];
  const edit = (step: (c: YamlObject) => void) => onChange(i => { if (!isObject(i.choose)) i.choose = {}; step(i.choose as YamlObject); });
  return (
    <Stack gap={6}>
      <Button size="compact-xs" variant="light" aria-label="Add when" style={{ alignSelf: 'flex-start' }} onClick={() => edit(c => { (c.when as YamlObject[]).push({ test: 'true', items: [] }); })}>Add</Button>
      {when.map((w, k) => (
        <Group key={`${k}:${String(w.test)}`} gap={4} wrap="nowrap" align="flex-end">
          <TextInput size="xs" style={{ flex: 1 }} label={`When ${k + 1}: test`} defaultValue={String(w.test ?? '')}
            onBlur={e => { const v = e.currentTarget.value; edit(c => { (c.when as YamlObject[])[k].test = v; }); }} />
          <ActionIcon size="sm" variant="subtle" color="red" disabled={when.length === 1} title="Remove this when with its items"
            onClick={() => edit(c => { (c.when as YamlObject[]).splice(k, 1); })}>✕</ActionIcon>
        </Group>
      ))}
      <Checkbox size="xs" label="Else: items when no test is true" checked={Array.isArray(choose.else)}
        onChange={e => { const on = e.currentTarget.checked; edit(c => { if (on) c.else = []; else delete c.else; }); }} />
    </Stack>
  );
}
