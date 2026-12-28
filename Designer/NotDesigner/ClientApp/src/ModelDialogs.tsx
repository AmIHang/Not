// The dialogs a double-click opens: an entity, an interface or an association, edited in place (each change can be undone).
import { useState } from 'react';
import { Accordion, ActionIcon, Badge, Button, Checkbox, Group, NumberInput, Select, Stack, Tabs, Text, TextInput, Title, Tooltip } from '@mantine/core';
import { AddChoice, AddForm } from './AddButton';
import { ExpressionField } from './uiFields';
import type { AssociationDefinition, ClassDefinition, ConstructorDefinition, InterfaceDefinition, InterfaceReference, PropertyDefinition, ViewModelDefinition } from './api';
import { ASSOCIATIONS, COUNT_TEXT, editViewModel, find, free, fullName, identifier, nameFrom, renameIn, yamlType, type Box, type Count } from './modelState';

const typeText = (p: { type: string; maxLength: number | null; precision: number | null; scale: number | null }) =>
  yamlType(p.type) + (p.maxLength ? `(${p.maxLength})` : p.precision ? `(${p.precision}${p.scale != null ? `,${p.scale}` : ''})` : '');
export { typeText };

/** Name of a box: taken over when the field is left or Enter pressed, if valid. */
function NameField({ box, all, onRename }: { box: Box; all: Box[]; onRename: (name: string) => void }) {
  const [name, setName] = useState(box.name);
  const error = !identifier.test(name) ? 'A letter or _, then letters, digits or _.'
    : all.some(b => b.id !== box.id && b.fullName === fullName(box.namespace, name)) ? 'That name is taken.' : null;
  const commit = () => { if (!error && name !== box.name) onRename(name); };
  return (
    <TextInput label="Name" value={name} error={error} onChange={e => setName(e.currentTarget.value)} onBlur={commit} onKeyDown={e => e.key === 'Enter' && commit()} data-autofocus />
  );
}

function Properties({ title = 'Properties', properties, types, used = [], onEdit }: {
  /** used: ids taken elsewhere, which a new property does not get. */
  title?: string; properties: PropertyDefinition[]; types: string[]; used?: number[]; onEdit: (step: (list: PropertyDefinition[]) => void) => void;
}) {
  const add = () => onEdit(list => {
    let name = 'Property';
    for (let i = 2; list.some(p => p.name === name); i++) name = `Property${i}`;
    list.push({ id: Math.max(0, ...used, ...list.map(p => p.id)) + 1, name, type: 'String', required: false, maxLength: null, precision: null, scale: null });
  });
  return (
    <Stack gap={0}>
      <Group justify="space-between" mb={4}>
        <Text fw={500} size="sm">{title}</Text>
        <Button size="compact-xs" variant="light" onClick={add}>Add</Button>
      </Group>
      {properties.length === 0 && <Text size="xs" c="dimmed">None yet.</Text>}
      {properties.map((p, i) => (
        <PropertyRow key={p.id} property={p} types={types} first={i === 0} last={i === properties.length - 1}
          taken={properties.filter(o => o.id !== p.id).map(o => o.name)}
          onChange={step => onEdit(list => step(list.find(o => o.id === p.id)!))}
          onMove={by => onEdit(list => { const [moved] = list.splice(i, 1); list.splice(i + by, 0, moved); })}
          onRemove={() => onEdit(list => { list.splice(list.findIndex(o => o.id === p.id), 1); })} />
      ))}
    </Stack>
  );
}

function PropertyRow({ property: p, types, first, last, taken, onChange, onMove, onRemove }: {
  property: PropertyDefinition; types: string[]; first: boolean; last: boolean; taken: string[];
  onChange: (step: (p: PropertyDefinition) => void) => void; onMove: (by: number) => void; onRemove: () => void;
}) {
  const [name, setName] = useState(p.name);
  const error = !identifier.test(name) ? 'Not a name' : taken.includes(name) ? 'Taken' : null;
  const text = p.type === 'String' || p.type === 'LocalizedString';
  const commit = () => { if (!error && name !== p.name) onChange(o => { o.name = name; }); };
  const number = (v: string | number) => (typeof v === 'number' ? v : null);
  return (
    <Group className="er-property-row" gap={6} wrap="nowrap" align="flex-start">
      <TextInput size="xs" style={{ flex: 1 }} value={name} error={error} onChange={e => setName(e.currentTarget.value)} onBlur={commit}
        onKeyDown={e => e.key === 'Enter' && commit()} aria-label="Name" />
      <Select size="xs" w={130} data={types.map(t => ({ value: t, label: yamlType(t) }))} value={p.type} allowDeselect={false} aria-label="Type"
        onChange={v => v && onChange(o => {
          o.type = v;
          if (v !== 'String' && v !== 'LocalizedString') o.maxLength = null;
          if (v !== 'Decimal') { o.precision = null; o.scale = null; }
        })} />
      <NumberInput size="xs" w={76} placeholder={text ? 'length' : p.type === 'Decimal' ? 'precision' : ''} min={1} disabled={!text && p.type !== 'Decimal'}
        value={(text ? p.maxLength : p.precision) ?? ''} aria-label={text ? 'Max length' : 'Precision'}
        onChange={v => onChange(o => { if (text) o.maxLength = number(v); else o.precision = number(v); })} />
      <NumberInput size="xs" w={62} placeholder={p.type === 'Decimal' ? 'scale' : ''} min={0} disabled={p.type !== 'Decimal'} value={p.scale ?? ''} aria-label="Scale"
        onChange={v => onChange(o => { o.scale = number(v); })} />
      <Tooltip label="Required"><Checkbox mt={6} size="xs" checked={p.required} aria-label="Required" onChange={e => { const v = e.currentTarget.checked; onChange(o => { o.required = v; }); }} /></Tooltip>
      <Group gap={0} wrap="nowrap" mt={2}>
        <ActionIcon size="sm" variant="subtle" color="gray" disabled={first} title="Up" onClick={() => onMove(-1)}>↑</ActionIcon>
        <ActionIcon size="sm" variant="subtle" color="gray" disabled={last} title="Down" onClick={() => onMove(1)}>↓</ActionIcon>
        <ActionIcon size="sm" variant="subtle" color="red" title="Delete" onClick={onRemove}>✕</ActionIcon>
      </Group>
    </Group>
  );
}

function Footer({ onSheet, onTakeOff, onRemove, what }: { onSheet: boolean; onTakeOff: () => void; onRemove: () => void; what: string }) {
  return (
    <Group mt="md" gap="xs">
      {onSheet && <Button size="xs" variant="default" onClick={onTakeOff}>Off this sheet</Button>}
      <Button size="xs" color="red" variant="light" onClick={onRemove}>Delete {what}</Button>
    </Group>
  );
}

/** What one of the project's layers adds to an entity of a layer below; used: ids the layer has taken for the entity elsewhere. */
export interface Extension { key: string; layer: string; properties: PropertyDefinition[]; used: number[]; onEdit: (step: (list: PropertyDefinition[]) => void) => void }

function Extensions({ extensions, types }: { extensions: Extension[]; types: string[] }) {
  return extensions.map(e => <Properties key={e.key} title={`Added by layer ${e.layer}`} properties={e.properties} types={types} used={e.used} onEdit={e.onEdit} />);
}

/** What a box has from elsewhere (interfaces, layers), without what the extensions above or below list. */
const fromElsewhere = (box: Box, extensions: Extension[]) => box.properties.filter(p => p.from && !extensions.some(e => e.layer === p.from));

/** A box of a layer the project builds on: read only, but the project's layers may add properties to an entity. */
export function ForeignDialog({ box, types, extensions }: { box: Box; types: string[]; extensions: Extension[] }) {
  return (
    <Stack gap="xs">
      <Text size="sm" c="dimmed">
        {box.fullName}, layer {box.layer} (read only{extensions.length ? '; properties added here belong to your layer and are kept in the entity\'s table' : ''})
      </Text>
      {box.base && <Text size="sm">Base: {box.base}</Text>}
      {box.interfaces.length > 0 && <Text size="sm">Interfaces: {box.interfaces.join(', ')}</Text>}
      {[...box.properties.filter(p => !p.from), ...fromElsewhere(box, extensions)].map(p => <Text key={`${p.from}-${p.name}`} size="sm">{p.name}: {typeText(p)}{p.required ? ', required' : ''}{p.from ? ` (from ${p.from})` : ''}</Text>)}
      {box.references.map(r => <Text key={r.id} size="sm">{r.name} → {r.target}{r.required ? ', required' : ''}</Text>)}
      <Extensions extensions={extensions} types={types} />
    </Stack>
  );
}

export interface BoxActions {
  onRename: (name: string) => void;
  onRemove: () => void;
  onTakeOff: () => void;
  onSheet: boolean;
  /** Opens another box's dialog in this one's place. */
  onOpen: (id: string) => void;
}

/** An association of an entity as its dialog lists it: its own end and the other one; count as the model file writes it. */
export interface EntityAssociation {
  key: string; layer: string; id: number; editable: boolean;
  mine: { property: string; count: string };
  other: { box: Box | undefined; name: string; property: string; count: string };
}

const COUNT_LABEL: Record<string, string> = { '0..1': '0..1', '1': '1', '*': 'n' };

/** Boxes related to this one, each opened by a click; with onRemove they can be removed from the relation (removable: only those). */
function Related({ items, empty, onOpen, onRemove, removable = () => true }: {
  items: Box[]; empty: string; onOpen: (id: string) => void; onRemove?: (box: Box) => void; removable?: (box: Box) => boolean;
}) {
  if (items.length === 0) return <Text size="xs" c="dimmed">{empty}</Text>;
  return (
    <Stack gap={2}>
      {items.map(b => (
        <Group key={b.id} gap="xs" wrap="nowrap" className="er-related">
          <Button size="compact-sm" variant="subtle" color={b.kind === 'interface' ? 'green' : 'blue'} onClick={() => onOpen(b.id)}>{b.name}</Button>
          <Text size="xs" c="dimmed" style={{ flex: 1 }}>{b.fullName}{b.editable ? '' : `, layer ${b.layer}`}</Text>
          {onRemove && removable(b) && <ActionIcon size="sm" variant="subtle" color="red" title="Remove" onClick={() => onRemove(b)}>✕</ActionIcon>}
        </Group>
      ))}
    </Stack>
  );
}

const count = (n: number) => (n ? ` (${n})` : '');

export function EntityDialog({ box, all, types, interfaces, definition, extensions, layerNamespace, associations, derived, onEdit,
  onOpenAssociation, onRemoveAssociation, onAddAssociation, ...actions }: BoxActions & {
  box: Box; all: Box[]; types: string[]; interfaces: string[]; definition: ClassDefinition; extensions: Extension[]; layerNamespace: string;
  associations: EntityAssociation[]; derived: Box[];
  onEdit: (step: (c: ClassDefinition) => void) => void;
  onOpenAssociation: (layer: string, id: number) => void; onRemoveAssociation: (layer: string, id: number) => void;
  onAddAssociation: (other: string, left: Count, right: Count) => void;
}) {
  const ns = definition.namespace || layerNamespace;
  const bases = all.filter(b => b.kind === 'entity' && b.id !== box.id).map(b => b.fullName).sort();
  const setBase = (full: string | null) => onEdit(c => {
    const target = all.find(b => b.fullName === full);
    c.base = target ? nameFrom(ns, target) : null;
    if (c.base) c.mapping = null;
  });
  const [other, setOther] = useState<string | null>(null);
  const [kind, setKind] = useState<string>(ASSOCIATIONS[0].join(' '));
  const implemented = box.interfaces.map(i => all.find(b => b.fullName === i)).filter((b): b is Box => !!b);
  return (
    <Stack gap="sm">
      <Group justify="space-between"><Title order={5}>Entity</Title><Badge variant="light" size="sm" title="Class id within the layer">cid {definition.cid}</Badge></Group>
      <NameField box={box} all={all} onRename={actions.onRename} />
      <Group grow align="flex-start">
        <Select label="Base class" searchable clearable data={bases} value={box.base} onChange={setBase} />
        <TextInput label="Table" placeholder="default" defaultValue={definition.table ?? ''}
          onBlur={e => { const v = e.currentTarget.value.trim() || null; if (v !== definition.table) onEdit(c => { c.table = v; }); }} />
        <Select label="Mapping" placeholder="TPT" clearable disabled={!!definition.base} data={['TPT', 'TPH']} value={definition.mapping}
          onChange={v => onEdit(c => { c.mapping = v; })} />
      </Group>
      <Tabs defaultValue="properties" keepMounted={false}>
        <Tabs.List>
          <Tabs.Tab value="properties">Properties{count(definition.properties.length)}</Tabs.Tab>
          <Tabs.Tab value="associations">Associations{count(associations.length)}</Tabs.Tab>
          <Tabs.Tab value="interfaces">Interfaces{count(box.interfaces.length)}</Tabs.Tab>
          <Tabs.Tab value="derived">Derived{count(derived.length)}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="properties" pt="sm">
          <Stack gap="sm">
            <Properties properties={definition.properties} types={types} onEdit={step => onEdit(c => step(c.properties))}
              used={extensions.filter(e => e.layer === box.layer).flatMap(e => e.properties.map(p => p.id))} />
            <Extensions extensions={extensions} types={types} />
          </Stack>
          {fromElsewhere(box, extensions).map(p => (
            <Text key={`${p.from}-${p.name}`} size="xs" c="dimmed" mt={4}>{p.name}: {typeText(p)} (from {p.from})</Text>
          ))}
        </Tabs.Panel>
        <Tabs.Panel value="associations" pt="sm">
          <Stack gap={4}>
            <Group>
              <AddForm label="Add association" width={320}>
                {close => (
                  <form onSubmit={e => { e.preventDefault(); if (!other) return; const [l, r] = kind.split(' ') as [Count, Count]; onAddAssociation(other, l, r); setOther(null); close(); }}>
                    <Stack gap="xs">
                      <Select size="xs" label="To" placeholder="Entity" searchable comboboxProps={{ withinPortal: false }} data-autofocus
                        data={all.filter(b => b.kind === 'entity' && b.id !== box.id).map(b => ({ value: b.id, label: b.fullName }))} value={other} onChange={setOther} />
                      <Select size="xs" label={`${box.name} : other`} allowDeselect={false} comboboxProps={{ withinPortal: false }} value={kind} onChange={v => v && setKind(v)}
                        data={ASSOCIATIONS.map(([l, r]) => ({ value: `${l} ${r}`, label: `${COUNT_TEXT[l]} : ${COUNT_TEXT[r]}` }))} />
                      <Group justify="flex-end"><Button size="xs" type="submit" disabled={!other}>Add</Button></Group>
                    </Stack>
                  </form>
                )}
              </AddForm>
            </Group>
            {associations.length === 0 && <Text size="xs" c="dimmed">None yet.</Text>}
            {associations.map(a => (
              <Group key={a.key} gap="xs" wrap="nowrap" className="er-related">
                <Text size="sm" style={{ flex: 1 }}>
                  <b>{a.mine.property || '–'}</b> → {a.other.box
                    ? <Button size="compact-sm" variant="subtle" onClick={() => actions.onOpen(a.other.box!.id)}>{a.other.box.name}</Button> : a.other.name}
                  <Text span size="xs" c="dimmed"> {COUNT_LABEL[a.other.count]} : {COUNT_LABEL[a.mine.count]}{a.other.property ? `, back: ${a.other.property}` : ''}{a.editable ? '' : `, layer ${a.layer}`}</Text>
                </Text>
                {a.editable && <>
                  <Button size="compact-xs" variant="default" onClick={() => onOpenAssociation(a.layer, a.id)}>Edit</Button>
                  <ActionIcon size="sm" variant="subtle" color="red" title="Delete the association" onClick={() => onRemoveAssociation(a.layer, a.id)}>✕</ActionIcon>
                </>}
              </Group>
            ))}
          </Stack>
        </Tabs.Panel>
        <Tabs.Panel value="interfaces" pt="sm">
          <Stack gap="xs">
            <Group><AddChoice label="Add interface" data={interfaces.filter(i => !box.interfaces.includes(i))}
              onAdd={full => onEdit(c => { c.interfaces.push(nameFrom(ns, all.find(b => b.fullName === full)!)); })} /></Group>
            <Related items={implemented} empty="It has no interfaces." onOpen={actions.onOpen}
              onRemove={i => onEdit(c => { c.interfaces = c.interfaces.filter(n => find(all, n, ns, 'interface')?.id !== i.id); })} />
          </Stack>
        </Tabs.Panel>
        <Tabs.Panel value="derived" pt="sm">
          <Related items={derived} empty="No entity derives from it." onOpen={actions.onOpen} />
        </Tabs.Panel>
      </Tabs>
      <Footer {...actions} what="entity" />
    </Stack>
  );
}

/** References to entities, without a property on the other side: those of an interface or view model. */
function References({ references, all, namespace: ns, hint, onEdit }: {
  references: InterfaceReference[]; all: Box[]; namespace: string; hint: string; onEdit: (step: (list: InterfaceReference[]) => void) => void;
}) {
  const entities = all.filter(b => b.kind === 'entity').map(b => b.fullName).sort();
  return (
    <Stack gap={6}>
      <Group justify="space-between">
        <Text size="xs" c="dimmed">{hint}</Text>
        <Button size="compact-xs" variant="light" onClick={() => onEdit(list => {
          list.push({ id: Math.max(0, ...list.map(r => r.id)) + 1, name: free('Reference', list.map(r => r.name)), class: entities[0] ?? '', required: false });
        })}>Add</Button>
      </Group>
      {references.map(r => (
        <Group key={r.id} gap={6} wrap="nowrap">
          <TextInput size="xs" style={{ flex: 1 }} defaultValue={r.name} aria-label="Name" error={identifier.test(r.name) ? null : 'Not a name'}
            onBlur={e => { const v = e.currentTarget.value; if (v !== r.name) onEdit(list => { list.find(o => o.id === r.id)!.name = v; }); }} />
          <Select size="xs" style={{ flex: 1 }} searchable data={entities} aria-label="Entity" allowDeselect={false}
            value={find(all, r.class, ns, 'entity')?.fullName ?? null}
            onChange={v => v && onEdit(list => { list.find(o => o.id === r.id)!.class = nameFrom(ns, all.find(b => b.fullName === v)!); })} />
          <Tooltip label="Required"><Checkbox size="xs" checked={r.required} aria-label="Required"
            onChange={e => { const v = e.currentTarget.checked; onEdit(list => { list.find(o => o.id === r.id)!.required = v; }); }} /></Tooltip>
          <ActionIcon size="sm" variant="subtle" color="red" title="Delete" onClick={() => onEdit(list => { list.splice(list.findIndex(o => o.id === r.id), 1); })}>✕</ActionIcon>
        </Group>
      ))}
    </Stack>
  );
}

const signature = (name: string, c: ConstructorDefinition | undefined) =>
  `${name}(${(c?.parameters ?? []).map(p => `${p.class?.split('.').pop() ?? yamlType(p.type ?? '?')} ${p.name}`).join(', ')})`;

/** How a workflow can create a view model: what each constructor takes, and what the members start with. */
function Constructors({ definition: v, all, types, namespace: ns, onEdit }: {
  definition: ViewModelDefinition; all: Box[]; types: string[]; namespace: string; onEdit: (step: (list: ConstructorDefinition[]) => void) => void;
}) {
  const [open, setOpen] = useState<string | null>(null);
  const entities = all.filter(b => b.kind === 'entity').map(b => b.fullName).sort();
  const nameOf = (entity: Box) => entity.name[0].toLowerCase() + entity.name.slice(1);
  const rename = (c: ConstructorDefinition, id: number, name: string) => {
    const p = c.parameters.find(x => x.id === id)!;
    if (identifier.test(p.name) && identifier.test(name)) for (const [k, value] of Object.entries(c.values)) c.values[k] = renameIn(value, p.name, name);
    p.name = name;
  };
  const nextId = (items: { id: number }[]) => Math.max(0, ...items.map(i => i.id)) + 1;
  // The one without parameters is always there; the file has it only when it sets something.
  const plain = v.constructors.find(c => c.parameters.length === 0 && Object.keys(c.values).length > 0) ?? v.constructors.find(c => c.parameters.length === 0);
  const others = v.constructors.filter(c => c !== plain);
  const add = () => {
    const id = nextId(v.constructors);
    // An entity none of the others takes alone (C# tells constructors apart by their types), first one it refers to.
    const entity = [...v.references.map(r => find(all, r.class, ns, 'entity')?.fullName), ...entities].find(e => e && !v.constructors.some(c => c.parameters.length === 1 && find(all, c.parameters[0].class, ns, 'entity')?.fullName === e));
    const target = all.find(b => b.fullName === entity);
    const name = free(target ? nameOf(target) : 'value', v.constructors.flatMap(c => c.parameters.map(p => p.name)));
    onEdit(list => { list.push({ id, parameters: [{ id: 1, name, type: target ? null : 'String', class: target ? nameFrom(ns, target) : null }], values: {} }); });
    setOpen(String(id));
  };
  const members = [...v.properties, ...v.references].map(m => m.name);
  const body = (c: ConstructorDefinition | undefined) => {
    const edit = (step: (c: ConstructorDefinition) => void) => onEdit(list => {
      let mine = list.find(o => o.id === c?.id);
      if (!mine) list.push(mine = { id: nextId(list), parameters: [], values: {} });
      step(mine);
      if (!c?.parameters.length && Object.keys(mine.values).length === 0) list.splice(list.indexOf(mine), 1);
    });
    return (
      <Stack gap={6}>
        {c && c !== plain && <>
          <Group justify="space-between">
            <Text fw={500} size="sm">Parameters</Text>
            <Button size="compact-xs" variant="light" onClick={() => edit(o => { o.parameters.push({ id: nextId(o.parameters), name: free('value', o.parameters.map(p => p.name)), type: 'String', class: null }); })}>Add</Button>
          </Group>
          {c.parameters.map(p => (
            <Group key={p.id} gap={6} wrap="nowrap" align="flex-start">
              <TextInput key={p.name} size="xs" style={{ flex: 1 }} defaultValue={p.name} aria-label="Parameter name"
                error={!identifier.test(p.name) ? 'Not a name' : c.parameters.some(o => o.id !== p.id && o.name === p.name) ? 'Taken' : null}
                onBlur={e => {
                  const name = e.currentTarget.value.trim();
                  if (name !== p.name) edit(o => rename(o, p.id, name));
                }} />
              <Select size="xs" style={{ flex: 1 }} searchable allowDeselect={false} aria-label="Parameter type"
                data={[{ group: 'Values', items: types.map(t => ({ value: t, label: yamlType(t) })) }, { group: 'Entities', items: entities }]}
                value={p.class ? find(all, p.class, ns, 'entity')?.fullName ?? null : p.type}
                onChange={t => t && edit(o => {
                  const x = o.parameters.find(y => y.id === p.id)!, target = all.find(b => b.kind === 'entity' && b.fullName === t);
                  const old = find(all, x.class, ns, 'entity');
                  x.type = target ? null : t;
                  x.class = target ? nameFrom(ns, target) : null;
                  // A name nobody chose yet follows the entity.
                  if (target && (/^value\d*$/.test(x.name) || (old && nameOf(old) === x.name))) rename(o, x.id, free(nameOf(target), o.parameters.map(y => y.name)));
                })} />
              <ActionIcon mt={4} size="sm" variant="subtle" color="red" title="Delete the parameter" disabled={c.parameters.length === 1}
                onClick={() => edit(o => { o.parameters = o.parameters.filter(x => x.id !== p.id); })}>✕</ActionIcon>
            </Group>
          ))}
        </>}
        <Text fw={500} size="sm">Start values</Text>
        {members.length === 0 && <Text size="xs" c="dimmed">It has no properties or references yet.</Text>}
        {members.map(m => (
          <ExpressionField key={m} label={m} value={c?.values[m] ?? ''} names={(c?.parameters ?? []).map(p => p.name)} placeholder="empty"
            onChange={value => edit(o => { if (value) o.values[m] = value; else delete o.values[m]; })} />
        ))}
        {c && c !== plain && (
          <Group><Button size="compact-xs" color="red" variant="light" onClick={() => onEdit(list => { list.splice(list.findIndex(o => o.id === c.id), 1); })}>Delete constructor</Button></Group>
        )}
      </Stack>
    );
  };
  return (
    <Stack gap="xs">
      <Group justify="space-between" wrap="nowrap">
        <Text size="xs" c="dimmed">How a workflow can create it, and what it starts with: C# expressions, e.g. true, "text" or company.City.</Text>
        <Button size="compact-xs" variant="light" onClick={add}>Add</Button>
      </Group>
      <Accordion variant="contained" value={open} onChange={setOpen} keepMounted={false}>
        {[plain, ...others].map((c, i) => (
          <Accordion.Item key={i === 0 ? 'plain' : c!.id} value={i === 0 ? 'plain' : String(c!.id)}>
            <Accordion.Control><Text size="sm" ff="monospace">{signature(v.name, c)}{i === 0 && <Text span size="xs" c="dimmed" ff="text"> always there</Text>}</Text></Accordion.Control>
            <Accordion.Panel>{body(c)}</Accordion.Panel>
          </Accordion.Item>
        ))}
      </Accordion>
    </Stack>
  );
}

/** A view model: what a workflow's dialog edits. It is no entity: no table, base, interfaces or associations. */
export function ViewModelDialog({ box, all, types, definition, layerNamespace, onEdit, ...actions }: BoxActions & {
  box: Box; all: Box[]; types: string[]; definition: ViewModelDefinition; layerNamespace: string; onEdit: (step: (v: ViewModelDefinition) => void) => void;
}) {
  const ns = definition.namespace || layerNamespace;
  return (
    <Stack gap="sm">
      <Group justify="space-between"><Title order={5}>View model</Title><Badge variant="light" color="violet" size="sm" title="Id within the layer (shared with classes and interfaces)">cid {definition.cid}</Badge></Group>
      <Text size="xs" c="dimmed">No entity: it has no table and is never saved. A workflow creates it and edits it in a dialog (steps Create and Edit form).</Text>
      <NameField box={box} all={all} onRename={actions.onRename} />
      <Tabs defaultValue="properties" keepMounted={false} color="violet">
        <Tabs.List>
          <Tabs.Tab value="properties">Properties{count(definition.properties.length)}</Tabs.Tab>
          <Tabs.Tab value="references">References{count(definition.references.length)}</Tabs.Tab>
          <Tabs.Tab value="constructors">Constructors{count(Math.max(1, definition.constructors.length + (definition.constructors.some(c => c.parameters.length === 0) ? 0 : 1)))}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="properties" pt="sm">
          <Properties properties={definition.properties} types={types} onEdit={step => onEdit(v => editViewModel(v, () => step(v.properties)))} />
        </Tabs.Panel>
        <Tabs.Panel value="references" pt="sm">
          <References references={definition.references} all={all} namespace={ns} onEdit={step => onEdit(v => editViewModel(v, () => step(v.references)))}
            hint="To entities, which know nothing of the view model." />
        </Tabs.Panel>
        <Tabs.Panel value="constructors" pt="sm">
          <Constructors definition={definition} all={all} types={types} namespace={ns} onEdit={step => onEdit(v => step(v.constructors))} />
        </Tabs.Panel>
      </Tabs>
      <Footer {...actions} what="view model" />
    </Stack>
  );
}

export function InterfaceDialog({ box, all, types, definition, layerNamespace, implementers, onEdit, onAddImplementer, onRemoveImplementer, ...actions }: BoxActions & {
  box: Box; all: Box[]; types: string[]; definition: InterfaceDefinition; layerNamespace: string; implementers: Box[];
  onEdit: (step: (i: InterfaceDefinition) => void) => void; onAddImplementer: (id: string) => void; onRemoveImplementer: (box: Box) => void;
}) {
  const ns = definition.namespace || layerNamespace;
  const candidates = all.filter(b => b.kind === 'entity' && b.editable && !implementers.includes(b));
  return (
    <Stack gap="sm">
      <Group justify="space-between"><Title order={5}>Interface</Title><Badge variant="light" color="green" size="sm" title="Id within the layer (shared with classes)">cid {definition.cid}</Badge></Group>
      <NameField box={box} all={all} onRename={actions.onRename} />
      <Checkbox label="External: it exists in code already (its properties here must match it)" checked={definition.external}
        onChange={e => { const v = e.currentTarget.checked; onEdit(i => { i.external = v; }); }} />
      <Tabs defaultValue="properties" keepMounted={false} color="green">
        <Tabs.List>
          <Tabs.Tab value="properties">Properties{count(definition.properties.length)}</Tabs.Tab>
          <Tabs.Tab value="references">References{count(definition.references.length)}</Tabs.Tab>
          <Tabs.Tab value="implementers">Implemented by{count(implementers.length)}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="properties" pt="sm">
          <Properties properties={definition.properties} types={types} onEdit={step => onEdit(i => step(i.properties))} />
        </Tabs.Panel>
        <Tabs.Panel value="references" pt="sm">
          <References references={definition.references} all={all} namespace={ns} onEdit={step => onEdit(i => step(i.references))}
            hint="Every entity with the interface gets them; the entity referred to has no collection of them." />
        </Tabs.Panel>
        <Tabs.Panel value="implementers" pt="sm">
          <Stack gap="xs">
            <Group><AddChoice label="Add entity" data={candidates.map(b => ({ value: b.id, label: b.fullName }))} onAdd={onAddImplementer} /></Group>
            <Related items={implementers} empty="No entity has it yet." onOpen={actions.onOpen} onRemove={onRemoveImplementer} removable={b => b.editable} />
          </Stack>
        </Tabs.Panel>
      </Tabs>
      <Footer {...actions} what="interface" />
    </Stack>
  );
}

const MULTIPLICITIES = [{ value: '0..1', label: '0..1 (none or one)' }, { value: '1', label: '1 (exactly one)' }, { value: '*', label: '* (many)' }];

/** An association: its two ends, each a navigation property holding none or one, one, or many of the other side. */
export function AssociationDialog({ association: a, onEdit, onRemove }: {
  association: AssociationDefinition; onEdit: (step: (a: AssociationDefinition) => void) => void; onRemove: () => void;
}) {
  const end = (side: 'source' | 'target') => {
    const e = a[side], other = a[side === 'source' ? 'target' : 'source'];
    return (
      <Stack gap={6}>
        <Text fw={500} size="sm">{e.class}</Text>
        <TextInput size="xs" label={`Its property (to ${other.class})`} defaultValue={e.property} error={identifier.test(e.property) ? null : 'Not a name'}
          onBlur={ev => { const v = ev.currentTarget.value; if (v !== e.property) onEdit(x => { x[side].property = v; }); }} />
        <Select size="xs" label={`How many ${other.class} it holds`} data={MULTIPLICITIES} value={e.multiplicity} allowDeselect={false}
          onChange={v => v && onEdit(x => { x[side].multiplicity = v; })} />
      </Stack>
    );
  };
  return (
    <Stack gap="sm">
      <Group justify="space-between"><Title order={5}>Association</Title><Badge variant="light" size="sm">id {a.id}</Badge></Group>
      <Group grow align="flex-start">{end('source')}{end('target')}</Group>
      {a.source.multiplicity === '*' && a.target.multiplicity === '*' && <Text size="xs" c="red">Many on both sides is not supported.</Text>}
      <Group mt="md"><Button size="xs" color="red" variant="light" onClick={onRemove}>Delete association</Button></Group>
    </Stack>
  );
}
