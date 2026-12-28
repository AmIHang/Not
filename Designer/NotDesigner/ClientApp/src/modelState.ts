// The model as the designer draws and edits it: the own layers' declarations as drafts, and boxes for every class and interface.
import type { AssociationDefinition, ClassDefinition, InterfaceDefinition, ModelView, Sheets } from './api';

/** What an own layer declares as it is being edited, and its sheets. */
export interface Draft { classes: ClassDefinition[]; interfaces: InterfaceDefinition[]; associations: AssociationDefinition[]; sheets: Sheets }
export type Drafts = Record<string, Draft>;

export type Kind = 'entity' | 'interface';

/** A property as a box shows it; from: the interface or layer it comes from, if not the box itself. */
export interface BoxProperty { name: string; type: string; required: boolean; maxLength: number | null; precision: number | null; scale: number | null; from: string | null }

/** An interface's reference; target: the full name of its class, if found. */
export interface BoxReference { id: number; name: string; target: string | null; required: boolean }

/** A class or interface as drawn: id stays the same while it is renamed (own ones: layer#cid). Base and interfaces as full names. */
export interface Box {
  id: string; kind: Kind; layer: string; cid: number | null; name: string; namespace: string; fullName: string;
  base: string | null; interfaces: string[]; properties: BoxProperty[]; references: BoxReference[]; editable: boolean;
}

export const AUTO = 'Classes';

/** An association end as the model file has it: how many of the other side it holds. */
export type Count = '1' | '0..1' | '*';
/** The kinds of association "L : R" (many to many is not supported): each on the L side has R of the other, each on the R side L of it. */
export const ASSOCIATIONS: [Count, Count][] = [['1', '*'], ['0..1', '*'], ['1', '1'], ['0..1', '1'], ['0..1', '0..1']];
export const COUNT_TEXT: Record<Count, string> = { '1': '1', '0..1': '0..1', '*': 'n' };
export const COUNT_WORDS: Record<Count, string> = { '1': 'exactly one', '0..1': 'none or one', '*': 'many' };
export const identifier = /^[A-Za-z_][A-Za-z0-9_]*$/;
export const fullName = (ns: string, name: string) => (ns ? `${ns}.${name}` : name);
/** A sheet names what belongs to its package plainly, the rest in full. */
export const keyOf = (pkg: string, box: { namespace: string; name: string; fullName: string }) => (box.namespace === pkg ? box.name : box.fullName);
export const resolveKey = (pkg: string, key: string) => (key.includes('.') ? key : fullName(pkg, key));
/** An association on a sheet: its id, after its layer's name if that is not the sheet's. */
export const associationKey = (sheetLayer: string, layer: string, id: number) => (layer === sheetLayer ? `${id}` : `${layer}.${id}`);
export const yamlType = (type: string) => type[0].toLowerCase() + type.slice(1);
export const plural = (name: string) => (/[sxz]$/.test(name) ? `${name}es` : /[^aeiou]y$/.test(name) ? `${name.slice(0, -1)}ies` : `${name}s`);

/** A class or interface by a name as the model resolves it: full, else in the namespace, else the only one of that name. */
export function find(all: Box[], name: string | null | undefined, ns: string, kind?: Kind): Box | undefined {
  if (!name) return undefined;
  const of = kind ? all.filter(b => b.kind === kind) : all;
  const named = of.filter(b => b.name === name);
  return of.find(b => b.fullName === name) ?? of.find(b => b.fullName === fullName(ns, name)) ?? (named.length === 1 ? named[0] : undefined);
}

/** How a box names another: plainly within its own namespace, else in full. */
export const nameFrom = (ns: string, target: Box) => (target.namespace === ns ? target.name : target.fullName);

export function drafts(view: ModelView): Drafts {
  return Object.fromEntries(Object.entries(view.own).map(([layer, own]) => [layer, {
    ...structuredClone(own),
    sheets: structuredClone(view.sheets[layer] ?? { packages: {} }),
  }]));
}

export function boxes(view: ModelView, current: Drafts): Box[] {
  const ns = Object.fromEntries(view.layers.map(l => [l.name, l.namespace]));
  const result: Box[] = [];
  const raw = new Map<string, { base: string | null; interfaces: string[]; references: { name: string; class: string }[] }>();
  for (const layer of view.layers) {
    const draft = current[layer.name];
    if (!draft) {
      for (const c of view.classes.filter(c => c.layer === layer.name))
        result.push({
          id: c.fullName, kind: 'entity', layer: c.layer, cid: null, name: c.name, namespace: c.namespace, fullName: c.fullName, base: c.base,
          interfaces: c.interfaces, references: [], editable: false,
          properties: c.properties.map(p => ({ ...p.definition, from: p.interface ?? (p.layer !== c.layer ? p.layer : null) })),
        });
      for (const i of view.interfaces.filter(i => i.layer === layer.name))
        result.push({
          id: i.fullName, kind: 'interface', layer: i.layer, cid: null, name: i.name, namespace: i.namespace, fullName: i.fullName, base: null,
          interfaces: [], editable: false, properties: i.definition.properties.map(p => ({ ...p, from: null })),
          references: i.definition.references.map(r => ({ id: r.id, name: r.name, target: i.referenceTargets[r.name] ?? null, required: r.required })),
        });
      continue;
    }
    const loaded = view.own[layer.name];
    for (const c of draft.classes) {
      const namespace = c.namespace || ns[layer.name];
      const old = loaded.classes.find(o => o.cid === c.cid);
      const merged = old && view.classes.find(v => v.fullName === fullName(old.namespace || ns[layer.name], old.name));
      const box: Box = {
        id: `${layer.name}#${c.cid}`, kind: 'entity', layer: layer.name, cid: c.cid, name: c.name, namespace, fullName: fullName(namespace, c.name),
        base: null, interfaces: [], references: [], editable: true,
        properties: [
          ...c.properties.map(p => ({ ...p, from: null })),
          // What higher layers add: shown, edited where they are declared (interfaces' properties follow below).
          ...(merged?.properties.filter(p => !p.interface && p.layer !== layer.name).map(p => ({ ...p.definition, from: p.layer })) ?? []),
        ],
      };
      result.push(box);
      raw.set(box.id, { base: c.base, interfaces: c.interfaces, references: [] });
    }
    for (const i of draft.interfaces) {
      const namespace = i.namespace || ns[layer.name];
      const box: Box = {
        id: `${layer.name}#${i.cid}`, kind: 'interface', layer: layer.name, cid: i.cid, name: i.name, namespace, fullName: fullName(namespace, i.name),
        base: null, interfaces: [], editable: true, properties: i.properties.map(p => ({ ...p, from: null })),
        references: i.references.map(r => ({ id: r.id, name: r.name, target: null, required: r.required })),
      };
      result.push(box);
      raw.set(box.id, { base: null, interfaces: [], references: i.references });
    }
  }
  // Names of own declarations as full names, the way the model resolves them.
  for (const box of result) {
    const names = raw.get(box.id);
    if (!names) continue;
    box.base = names.base ? find(result, names.base, box.namespace, 'entity')?.fullName ?? names.base : null;
    box.interfaces = names.interfaces.map(n => find(result, n, box.namespace, 'interface')?.fullName ?? n);
    // The interfaces' properties as they are being edited.
    for (const name of box.interfaces)
      box.properties.push(...(result.find(b => b.fullName === name)?.properties.filter(p => !p.from).map(p => ({ ...p, from: name })) ?? []));
    box.references.forEach((r, i) => { r.target = find(result, names.references[i].class, box.namespace, 'entity')?.fullName ?? null; });
  }
  return result;
}

/** The next free id of a layer's classes and interfaces (they share one), not reusing one that was saved. */
export function nextCid(view: ModelView, current: Drafts, layer: string) {
  const d = current[layer], o = view.own[layer];
  return Math.max(0, ...[...d.classes, ...d.interfaces, ...o.classes, ...o.interfaces].map(c => c.cid)) + 1;
}

export function nextAssociationId(view: ModelView, current: Drafts, layer: string) {
  return Math.max(0, ...[...current[layer].associations, ...view.own[layer].associations].map(a => a.id)) + 1;
}

/** A name not yet taken, e.g. Property2. */
export function free(name: string, taken: string[]) {
  let candidate = name;
  for (let i = 2; taken.includes(candidate); i++) candidate = `${name}${i}`;
  return candidate;
}

/** Every place a box is named in the drafts: bases, interfaces, associations, interfaces' references and sheets. */
function eachName(d: Drafts, layerNs: Record<string, string>, visit: (value: string, ownerNs: string, set: (v: string) => void, kind: Kind) => void) {
  for (const [layer, draft] of Object.entries(d)) {
    for (const c of draft.classes) {
      const ns = c.namespace || layerNs[layer];
      if (c.base) visit(c.base, ns, v => { c.base = v; }, 'entity');
      c.interfaces.forEach((n, i) => visit(n, ns, v => { c.interfaces[i] = v; }, 'interface'));
    }
    for (const i of draft.interfaces)
      for (const r of i.references) visit(r.class, i.namespace || layerNs[layer], v => { r.class = v; }, 'entity');
    for (const a of draft.associations)
      for (const end of [a.source, a.target]) visit(end.class, layerNs[layer], v => { end.class = v; }, 'entity');
  }
}

/** A box's new name or namespace, also where it is named. */
export function renameBox(d: Drafts, all: Box[], layerNs: Record<string, string>, box: Box, name: string, namespace: string | null) {
  const ns = namespace || layerNs[box.layer], newFull = fullName(ns, name);
  const unique = all.filter(b => b.name === box.name).length === 1;
  const names = (value: string, ownerNs: string) => value === box.fullName || (value === box.name && (ownerNs === box.namespace || unique));
  eachName(d, layerNs, (value, ownerNs, set, kind) => {
    if (kind === box.kind && names(value, ownerNs)) set(ownerNs === ns ? name : newFull);
  });
  for (const draft of Object.values(d))
    for (const [pkg, { sheets }] of Object.entries(draft.sheets.packages))
      for (const sheet of sheets)
        for (const key of Object.keys(sheet.classes))
          if (resolveKey(pkg, key) === box.fullName) {
            const spot = sheet.classes[key];
            delete sheet.classes[key];
            sheet.classes[pkg === ns ? name : newFull] = spot;
          }
  const own = d[box.layer];
  const declared = box.kind === 'entity' ? own.classes.find(c => c.cid === box.cid)! : own.interfaces.find(i => i.cid === box.cid)!;
  declared.name = name;
  declared.namespace = namespace;
}

/** Deletes associations, and where their ends are on sheets (a later one may get the id). */
export function removeAssociations(d: Drafts, layer: string, gone: (a: AssociationDefinition) => boolean) {
  for (const a of d[layer].associations.filter(gone))
    for (const [sheetLayer, draft] of Object.entries(d))
      for (const { sheets } of Object.values(draft.sheets.packages))
        for (const sheet of sheets) delete sheet.associations[associationKey(sheetLayer, layer, a.id)];
  d[layer].associations = d[layer].associations.filter(a => !gone(a));
}

/** Deletes a box: and what needs it (its associations, references to it; bases and interfaces naming it are cleared), and its places on sheets. */
export function removeBox(d: Drafts, all: Box[], layerNs: Record<string, string>, box: Box) {
  const is = (value: string, ownerNs: string) => find(all, value, ownerNs, box.kind)?.id === box.id;
  const own = d[box.layer];
  if (box.kind === 'entity') own.classes = own.classes.filter(c => c.cid !== box.cid);
  else own.interfaces = own.interfaces.filter(i => i.cid !== box.cid);
  for (const [layer, draft] of Object.entries(d)) {
    for (const c of draft.classes) {
      const ns = c.namespace || layerNs[layer];
      if (c.base && box.kind === 'entity' && is(c.base, ns)) c.base = null;
      if (box.kind === 'interface') c.interfaces = c.interfaces.filter(n => !is(n, ns));
    }
    if (box.kind === 'entity') {
      for (const i of draft.interfaces) i.references = i.references.filter(r => !is(r.class, i.namespace || layerNs[layer]));
      removeAssociations(d, layer, a => is(a.source.class, layerNs[layer]) || is(a.target.class, layerNs[layer]));
    }
    for (const [pkg, { sheets }] of Object.entries(draft.sheets.packages))
      for (const sheet of sheets)
        for (const key of Object.keys(sheet.classes))
          if (resolveKey(pkg, key) === box.fullName) delete sheet.classes[key];
  }
}
