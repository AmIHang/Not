// The dialogs a double-click opens: an entity, an interface or an association, edited in place (each change can be undone).
import { useState } from 'react';
import { ActionIcon, Badge, Button, Checkbox, Group, NumberInput, Select, Stack, Tabs, Text, TextInput, Title, Tooltip } from '@mantine/core';
import { AddChoice, AddForm } from './AddButton';
import type { AssociationDefinition, ClassDefinition, InterfaceDefinition, InterfaceReference, PropertyDefinition, ViewModelDefinition } from './api';
import { ASSOCIATIONS, COUNT_TEXT, find, free, fullName, identifier, nameFrom, yamlType, type Box, type Count } from './modelState';

const typeText = (p: { type: string; maxLength: number | null; precision: number | null; scale: number | null }) =>
  yamlType(p.type) + (p.maxLength ? `(${p.maxLength})` : p.precision ? `(${p.precision}${p.scale != null ? `,${p.scale}` : ''})` : '');
export { typeText };

/** Name and package of a box: taken over when the field is left or Enter pressed, if valid. */
function NameFields({ box, all, layerNamespace, namespace: initial, onRename }: {
  box: Box; all: Box[]; layerNamespace: string; namespace: string | null; onRename: (name: string, namespace: string | null) => void;
}) {
  const [name, setName] = useState(box.name);
  const [namespace, setNamespace] = useState(initial ?? '');
  const error = !identifier.test(name) ? 'A letter or _, then letters, digits or _.'
    : all.some(b => b.id !== box.id && b.fullName === fullName(namespace || layerNamespace, name)) ? 'That name is taken.' : null;
  const commit = () => { if (!error && (name !== box.name || (namespace || null) !== initial)) onRename(name, namespace || null); };
  return (
    <Group grow align="flex-start">
      <TextInput label="Name" value={name} error={error} onChange={e => setName(e.currentTarget.value)} onBlur={commit} onKeyDown={e => e.key === 'Enter' && commit()} data-autofocus />
      <TextInput label="Package" placeholder={layerNamespace} description="Empty: the layer's namespace" value={namespace}
        onChange={e => setNamespace(e.currentTarget.value)} onBlur={commit} onKeyDown={e => e.key === 'Enter' && commit()} />
    </Group>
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
  onRename: (name: string, namespace: string | null) => void;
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
      <NameFields box={box} all={all} layerNamespace={layerNamespace} namespace={definition.namespace} onRename={actions.onRename} />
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

/** A view model: what a workflow's dialog edits. It is no entity: no table, base, interfaces or associations. */
export function ViewModelDialog({ box, all, types, definition, layerNamespace, onEdit, ...actions }: BoxActions & {
  box: Box; all: Box[]; types: string[]; definition: ViewModelDefinition; layerNamespace: string; onEdit: (step: (v: ViewModelDefinition) => void) => void;
}) {
  return (
    <Stack gap="sm">
      <Group justify="space-between"><Title order={5}>View model</Title><Badge variant="light" color="violet" size="sm" title="Id within the layer (shared with classes and interfaces)">cid {definition.cid}</Badge></Group>
      <Text size="xs" c="dimmed">No entity: it has no table and is never saved. A workflow creates it and edits it in a dialog (steps Create and Edit form).</Text>
      <NameFields box={box} all={all} layerNamespace={layerNamespace} namespace={definition.namespace} onRename={actions.onRename} />
      <Properties properties={definition.properties} types={types} onEdit={step => onEdit(v => step(v.properties))} />
      <Text fw={500} size="sm">References</Text>
      <References references={definition.references} all={all} namespace={definition.namespace || layerNamespace} onEdit={step => onEdit(v => step(v.references))}
        hint="To entities, which know nothing of the view model." />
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
      <NameFields box={box} all={all} layerNamespace={layerNamespace} namespace={definition.namespace} onRename={actions.onRename} />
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
