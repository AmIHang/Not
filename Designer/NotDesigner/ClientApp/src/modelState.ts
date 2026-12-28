// The model as the designer draws and edits it: the editable layers' declarations as drafts, and boxes for every class and interface.
import type { AssociationDefinition, ExtensionDefinition, ModelView, OwnLayer, PropertyDefinition, Sheets, ViewModelDefinition } from './api';

/** What an own layer declares as it is being edited, and its sheets. */
export interface Draft extends OwnLayer { sheets: Sheets }
export type Drafts = Record<string, Draft>;

export type Kind = 'entity' | 'interface' | 'viewModel';

/** A property as a box shows it; from: the interface or layer it comes from, if not the box itself. */
export interface BoxProperty { name: string; type: string; required: boolean; maxLength: number | null; precision: number | null; scale: number | null; from: string | null }

/** A reference of an interface or view model; target: the full name of its class, if found. */
export interface BoxReference { id: number; name: string; target: string | null; required: boolean }

/** A class, interface or view model as drawn: id stays the same while it is renamed (own ones: layer#cid). Base and interfaces as full names. */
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

const withIds = <T,>(items: T[]) => items.map((item, i) => ({ ...item, id: i + 1 }));

/** A view model's properties, references, constructors and their parameters with ids to tell them apart while they are edited. */
const numbered = (v: ViewModelDefinition): ViewModelDefinition => ({
  ...v, properties: withIds(v.properties), references: withIds(v.references), constructors: withIds(v.constructors.map(c => ({ ...c, parameters: withIds(c.parameters) }))),
});

/** Changes a view model's members; what its constructors set follows: a renamed one keeps its value, that of a removed one goes. */
export function editViewModel(v: ViewModelDefinition, step: (v: ViewModelDefinition) => void) {
  const names = () => new Map([...v.properties.map(p => [`p${p.id}`, p.name] as const), ...v.references.map(r => [`r${r.id}`, r.name] as const)]);
  const before = names();
  step(v);
  const after = names();
  const now = new Map([...before].map(([id, name]) => [name, after.get(id)]));
  for (const c of v.constructors)
    c.values = Object.fromEntries(Object.entries(c.values).map(([name, value]) => [now.has(name) ? now.get(name) : name, value]).filter(([name]) => name));
}

/** A C# expression with a parameter's new name, not in texts and not as a member of something else. */
export const renameIn = (expression: string, from: string, to: string) =>
  expression.replace(new RegExp(`"(?:[^"\\\\]|\\\\.)*"|(?<![\\w.])${from}(?!\\w)`, 'g'), m => (m.startsWith('"') ? m : to));

/** What a layer declares of a box's kind. */
export const declaredOf = (own: OwnLayer, kind: Kind) => (kind === 'entity' ? own.classes : kind === 'interface' ? own.interfaces : own.viewModels);

export function drafts(view: ModelView): Drafts {
  return Object.fromEntries(Object.entries(view.own).map(([layer, own]) => [layer, {
    ...structuredClone(own),
    viewModels: own.viewModels.map(numbered),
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
          // What the own layers add comes from their drafts (below).
          properties: c.properties.filter(p => p.interface || !current[p.layer])
            .map(p => ({ ...p.definition, from: p.interface ?? (p.layer !== c.layer ? p.layer : null) })),
        });
      for (const i of view.interfaces.filter(i => i.layer === layer.name))
        result.push({
          id: i.fullName, kind: 'interface', layer: i.layer, cid: null, name: i.name, namespace: i.namespace, fullName: i.fullName, base: null,
          interfaces: [], editable: false, properties: i.definition.properties.map(p => ({ ...p, from: null })),
          references: i.definition.references.map(r => ({ id: r.id, name: r.name, target: i.referenceTargets[r.name] ?? null, required: r.required })),
        });
      for (const v of view.viewModels.filter(v => v.layer === layer.name).map(v => ({ ...v, definition: numbered(v.definition) })))
        result.push({
          id: v.fullName, kind: 'viewModel', layer: v.layer, cid: null, name: v.name, namespace: v.namespace, fullName: v.fullName, base: null,
          interfaces: [], editable: false, properties: v.definition.properties.map(p => ({ ...p, from: null })),
          references: v.definition.references.map(r => ({ id: r.id, name: r.name, target: v.referenceTargets[r.name] ?? null, required: r.required })),
        });
      continue;
    }
    for (const c of draft.classes) {
      const namespace = c.namespace || ns[layer.name];
      const box: Box = {
        id: `${layer.name}#${c.cid}`, kind: 'entity', layer: layer.name, cid: c.cid, name: c.name, namespace, fullName: fullName(namespace, c.name),
        base: null, interfaces: [], references: [], editable: true,
        properties: [
          ...c.properties.map(p => ({ ...p, from: null })),
          // What layers that are not edited add to it, e.g. a package on a module that is.
          ...(view.classes.find(v => v.fullName === fullName(namespace, c.name))?.properties ?? [])
            .filter(p => !p.interface && !current[p.layer]).map(p => ({ ...p.definition, from: p.layer })),
        ],
      };
      result.push(box);
      raw.set(box.id, { base: c.base, interfaces: c.interfaces, references: [] });
    }
    for (const [kind, i] of [...draft.interfaces.map(i => ['interface', i] as const), ...draft.viewModels.map(v => ['viewModel', v] as const)]) {
      const namespace = i.namespace || ns[layer.name];
      const box: Box = {
        id: `${layer.name}#${i.cid}`, kind, layer: layer.name, cid: i.cid, name: i.name, namespace, fullName: fullName(namespace, i.name),
        base: null, interfaces: [], editable: true, properties: i.properties.map(p => ({ ...p, from: null })),
        references: i.references.map(r => ({ id: r.id, name: r.name, target: null, required: r.required })),
      };
      result.push(box);
      raw.set(box.id, { base: null, interfaces: [], references: i.references });
    }
  }
  // What the own layers add to classes. One a class has already is no second one: it may only make a text longer.
  for (const { name: layer } of view.layers)
    for (const e of current[layer]?.extensions ?? []) {
      const box = find(result, e.class, ns[layer], 'entity');
      for (const p of box?.properties ? e.properties : []) {
        const has = box!.properties.find(o => o.name === p.name);
        if (!has) box!.properties.push({ ...p, from: layer });
        else if (has.maxLength && p.maxLength) has.maxLength = Math.max(has.maxLength, p.maxLength);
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

/** What a layer adds to an entity: its extensions of it (mostly one; the files may name the entity plainly and in full). */
export const extensionsOf = (current: Drafts, all: Box[], layer: string, layerNs: string, box: Box): ExtensionDefinition[] =>
  current[layer].extensions.filter(e => find(all, e.class, layerNs, 'entity')?.id === box.id);

/** Changes the properties a layer adds to an entity: its first extension of it, made if there is none; one left empty goes. */
export function editExtension(d: Drafts, all: Box[], layer: string, layerNs: string, box: Box, at: number, step: (list: PropertyDefinition[]) => void) {
  let extension = extensionsOf(d, all, layer, layerNs, box)[at];
  if (!extension) d[layer].extensions.push(extension = { class: nameFrom(layerNs, box), interfaces: [], properties: [] });
  step(extension.properties);
  if (extension.properties.length === 0 && extension.interfaces.length === 0) d[layer].extensions = d[layer].extensions.filter(e => e !== extension);
}

/** The next free id of a layer's classes, interfaces and view models (they share one), not reusing one that was saved. */
export function nextCid(view: ModelView, current: Drafts, layer: string) {
  const d = current[layer], o = view.own[layer];
  return Math.max(0, ...[...d.classes, ...d.interfaces, ...d.viewModels, ...o.classes, ...o.interfaces, ...o.viewModels].map(c => c.cid)) + 1;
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

/** Every place a box is named in the drafts: bases, interfaces, extensions, associations, the references of interfaces and view models and what constructors take. */
function eachName(d: Drafts, layerNs: Record<string, string>, visit: (value: string, ownerNs: string, set: (v: string) => void, kind: Kind) => void) {
  for (const [layer, draft] of Object.entries(d)) {
    for (const c of draft.classes) {
      const ns = c.namespace || layerNs[layer];
      if (c.base) visit(c.base, ns, v => { c.base = v; }, 'entity');
      c.interfaces.forEach((n, i) => visit(n, ns, v => { c.interfaces[i] = v; }, 'interface'));
    }
    for (const i of [...draft.interfaces, ...draft.viewModels])
      for (const r of i.references) visit(r.class, i.namespace || layerNs[layer], v => { r.class = v; }, 'entity');
    for (const v of draft.viewModels)
      for (const p of v.constructors.flatMap(c => c.parameters)) if (p.class) visit(p.class, v.namespace || layerNs[layer], n => { p.class = n; }, 'entity');
    for (const e of draft.extensions) {
      visit(e.class, layerNs[layer], v => { e.class = v; }, 'entity');
      e.interfaces.forEach((n, i) => visit(n, layerNs[layer], v => { e.interfaces[i] = v; }, 'interface'));
    }
    for (const a of draft.associations)
      for (const end of [a.source, a.target]) visit(end.class, layerNs[layer], v => { end.class = v; }, 'entity');
  }
}

/** A box's new name, also where it is named. */
export function renameBox(d: Drafts, all: Box[], layerNs: Record<string, string>, box: Box, name: string) {
  const ns = box.namespace, newFull = fullName(ns, name);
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
  const declared = declaredOf(own, box.kind).find(c => c.cid === box.cid)!;
  declared.name = name;
}

/** Deletes associations, and where their ends are on sheets (a later one may get the id). */
export function removeAssociations(d: Drafts, layer: string, gone: (a: AssociationDefinition) => boolean) {
  for (const a of d[layer].associations.filter(gone))
    for (const [sheetLayer, draft] of Object.entries(d))
      for (const { sheets } of Object.values(draft.sheets.packages))
        for (const sheet of sheets) delete sheet.associations[associationKey(sheetLayer, layer, a.id)];
  d[layer].associations = d[layer].associations.filter(a => !gone(a));
}

/** Deletes a box: and what needs it (its associations, extensions, references to it, constructors that take it; bases and interfaces naming it are cleared), and its places on sheets. */
export function removeBox(d: Drafts, all: Box[], layerNs: Record<string, string>, box: Box) {
  const is = (value: string, ownerNs: string) => find(all, value, ownerNs, box.kind)?.id === box.id;
  const own = d[box.layer];
  if (box.kind === 'entity') own.classes = own.classes.filter(c => c.cid !== box.cid);
  else if (box.kind === 'interface') own.interfaces = own.interfaces.filter(i => i.cid !== box.cid);
  else own.viewModels = own.viewModels.filter(v => v.cid !== box.cid);
  for (const [layer, draft] of Object.entries(d)) {
    for (const c of draft.classes) {
      const ns = c.namespace || layerNs[layer];
      if (c.base && box.kind === 'entity' && is(c.base, ns)) c.base = null;
      if (box.kind === 'interface') c.interfaces = c.interfaces.filter(n => !is(n, ns));
    }
    // An extension of an entity goes with it; one left without anything goes too.
    draft.extensions = draft.extensions.filter(e => {
      if (box.kind === 'entity') return !is(e.class, layerNs[layer]);
      if (box.kind === 'viewModel') return true;
      const had = e.interfaces.length;
      e.interfaces = e.interfaces.filter(n => !is(n, layerNs[layer]));
      return e.interfaces.length === had || e.interfaces.length > 0 || e.properties.length > 0;
    });
    if (box.kind === 'entity') {
      for (const i of draft.interfaces) i.references = i.references.filter(r => !is(r.class, i.namespace || layerNs[layer]));
      for (const v of draft.viewModels)
        editViewModel(v, () => {
          v.references = v.references.filter(r => !is(r.class, v.namespace || layerNs[layer]));
          v.constructors = v.constructors.filter(c => !c.parameters.some(p => p.class && is(p.class, v.namespace || layerNs[layer])));
        });
      removeAssociations(d, layer, a => is(a.source.class, layerNs[layer]) || is(a.target.class, layerNs[layer]));
    }
    for (const [pkg, { sheets }] of Object.entries(draft.sheets.packages))
      for (const sheet of sheets)
        for (const key of Object.keys(sheet.classes))
          if (resolveKey(pkg, key) === box.fullName) delete sheet.classes[key];
  }
}
