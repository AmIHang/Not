import { createContext, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import {
  Background, BaseEdge, ConnectionMode, Controls, EdgeLabelRenderer, getSmoothStepPath, Handle, NodeResizer, Position, ReactFlow, ReactFlowProvider,
  useInternalNode, useNodesState, useReactFlow, useViewport, type Edge, type EdgeProps, type InternalNode, type Node, type NodeProps, type Viewport,
} from '@xyflow/react';
import '@xyflow/react/dist/style.css';
import { ActionIcon, Alert, Badge, Button, Group, Menu, Modal, NavLink, ScrollArea, Text, Textarea, TextInput, Tooltip } from '@mantine/core';
import { model as modelApi, type AssociationDefinition, type ModelView, type Multiplicity, type PropertyDefinition, type Sheet, type SheetAssociation, type SheetComment, type SheetEnd, type SheetPlace, type Sheets } from './api';
import { AssociationDialog, EntityDialog, ForeignDialog, InterfaceDialog, typeText, ViewModelDialog, type EntityAssociation, type Extension } from './ModelDialogs';
import { OutdatedNotice, useFollowedView, useOutdated, useUnsaved } from './files';
import type { UpdateScripts } from './UpdateScripts';
import {
  associationKey, ASSOCIATIONS, AUTO, boxes, COUNT_TEXT, declaredOf, drafts, editExtension, extensionsOf, find, free, fullName, identifier, keyOf, type Count, nameFrom, nextAssociationId, nextCid, plural, removeAssociations, removeBox, renameBox, resolveKey,
  type Box, type Drafts, type Kind,
} from './modelState';

const GRID = 20;
/** Boxes and comments are at least this wide. */
const MIN_WIDTH = 6 * GRID;
const DRAG_TYPE = 'application/x-not-type';

/** A sheet: its layer and package; sheet null: the package's classes in a grid, until something on it changes. */
interface Place { layer: string; pkg: string; sheet: string | null }

/** What a drag on the sheet does: select and move, draw a new entity, interface, view model or comment, or connect two boxes. */
/** An association "L : R": dragged from the entity on the L side to the one on the R side (1 : n from Customer to Order). */
type AssociationTool = `association ${Count} ${Count}`;
/** What is drawn on the sheet: a new box, or a comment. */
type Drawable = Kind | 'comment';
type Tool = 'select' | Drawable | AssociationTool | 'inherit' | 'implement';
const isAssociation = (tool: Tool): tool is AssociationTool => tool.startsWith('association ');
const countsOf = (tool: AssociationTool) => tool.split(' ').slice(1) as [Count, Count];
const connects = (tool: Tool) => isAssociation(tool) || tool === 'inherit' || tool === 'implement';

/** What stays as it is when the model is loaded again (after a save, say): the sheet shown, and the part of each one in view. */
interface Shown { place: Place | null; viewports: Map<string, Viewport> }
/** A sheet's key; the grid of a package and the first sheet made from it are the same one. */
const sheetKey = (p: Place) => `${p.layer}/${p.pkg}/${p.sheet ?? AUTO}`;

type Dialog = { box: string } | { layer: string; association: number } | null;

/** The comment whose text is being written: its index on the sheet, null for a new one. */
interface Commenting extends SheetComment { index: number | null }
/** A comment's node on the sheet: by its index. */
const commentNode = (index: number) => `c:${index}`;
const commentIndex = (id: string) => (id.startsWith('c:') ? Number(id.slice(2)) : null);

/** The classes on a sheet and their places; a package without sheets shows its boxes in a grid. */
function placesOn(place: Place, all: Box[], sheets: Sheets | undefined): (SheetPlace & { box: Box })[] {
  const sheet = place.sheet && sheets?.packages[place.pkg]?.sheets.find(s => s.name === place.sheet);
  if (sheet)
    return Object.entries(sheet.classes).flatMap(([key, p]) => {
      const box = all.find(b => b.fullName === resolveKey(place.pkg, key));
      return box ? [{ ...p, box }] : [];
    });
  return all.filter(b => b.layer === place.layer && b.namespace === place.pkg)
    .map((box, i) => ({ box, x: 40 + (i % 4) * 300, y: 40 + Math.floor(i / 4) * 280 }));
}

// ── The designer ──────────────────────────────────────────────────────────────

/**
 * The project's model as an ER diagram: tools on the left, a sheet in the middle, namespaces with their types and sheets on the right.
 * scripts: an application's update scripts, which a save brings up to date.
 */
export function ModelDesigner({ path, scripts }: { path: string; scripts: UpdateScripts | null }) {
  const { view, latest, saved, problem } = useFollowedView(() => modelApi.load(path), [path]);
  const shown = useRef<Shown>({ place: null, viewports: new Map() }).current;
  if (problem && !view) return <Alert color="red">{problem}</Alert>;
  if (!view) return <Text c="dimmed">Loading the model…</Text>;
  return <ReactFlowProvider><Designer key={view.version} path={path} view={view} latest={latest} onSaved={saved} shown={shown} scripts={scripts} /></ReactFlowProvider>;
}

function Designer({ path, view, latest, onSaved, shown, scripts }: {
  path: string; view: ModelView; latest: ModelView | null; onSaved: (v: ModelView) => void; shown: Shown; scripts: UpdateScripts | null;
}) {
  const saved = useMemo(() => drafts(view), [view]);
  const [history, setHistory] = useState({ list: [saved], at: 0 });
  const current = history.list[history.at];
  const dirty = JSON.stringify(current) !== JSON.stringify(saved);
  const all = useMemo(() => boxes(view, current), [view, current]);
  const ownLayers = Object.keys(view.own);
  const top = ownLayers.at(-1) ?? view.layers.at(-1)!.name;
  const layerNs = Object.fromEntries(view.layers.map(l => [l.name, l.namespace]));
  const [chosen, setPlace] = useState<Place>(() => {
    const last = shown.place;
    if (last && layerNs[last.layer] !== undefined
      && (last.sheet === null || view.sheets[last.layer]?.packages[last.pkg]?.sheets.some(s => s.name === last.sheet)))
      return last;
    const first = Object.entries(view.sheets[top]?.packages ?? {}).find(([, p]) => p.sheets.length > 0);
    return first ? { layer: top, pkg: first[0], sheet: first[1].sheets[0].name } : { layer: top, pkg: layerNs[top], sheet: null };
  });
  // Undo and redo take sheets away and bring them back: then the package's first one, or its grid.
  const place = useMemo<Place>(() => {
    const names = (current[chosen.layer]?.sheets ?? view.sheets[chosen.layer])?.packages[chosen.pkg]?.sheets.map(s => s.name) ?? [];
    return chosen.sheet !== null && names.includes(chosen.sheet) ? chosen : { ...chosen, sheet: names[0] ?? null };
  }, [chosen, current, view]);
  useEffect(() => { shown.place = place; }, [shown, place]);
  const [tool, setTool] = useState<Tool>('select');
  const [dialog, setDialog] = useState<Dialog>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const outdated = useOutdated(view, latest, dirty, saving, onSaved);
  const [naming, setNaming] = useState<{ title: string; value: string; taken: string[]; isPackage?: boolean; done: (name: string) => void } | null>(null);
  const [commenting, setCommenting] = useState<Commenting | null>(null);
  const editable = ownLayers.includes(place.layer);

  useUnsaved(dirty);
  useEffect(() => {
    const escape = (e: KeyboardEvent) => { if (e.key === 'Escape') setTool('select'); };
    window.addEventListener('keydown', escape);
    return () => window.removeEventListener('keydown', escape);
  }, []);

  /** Changes the drafts: a step undo goes back to. */
  const change = (step: (d: Drafts) => void) => {
    const next = structuredClone(current);
    step(next);
    setHistory({ list: [...history.list.slice(0, history.at + 1), next], at: history.at + 1 });
  };

  /** The sheet in the drafts; the grid of a package without sheets becomes its first sheet. */
  const sheetIn = (d: Drafts): Sheet => {
    const sheets = (d[place.layer].sheets.packages[place.pkg] ??= { sheets: [] }).sheets;
    let sheet = place.sheet ? sheets.find(s => s.name === place.sheet) : undefined;
    if (!sheet) {
      sheet = { name: AUTO, classes: Object.fromEntries(placesOn(place, all, undefined).map(p => [keyOf(place.pkg, p.box), { x: p.x, y: p.y }])), associations: {}, comments: [] };
      sheets.push(sheet);
      setPlace({ ...place, sheet: AUTO });
    }
    return sheet;
  };

  const save = async () => {
    setSaving(true); setProblem(null);
    let modelSaved = false;
    try {
      // Together: a layer may name what another one renames or adds.
      const changed = ownLayers.filter(layer => JSON.stringify(current[layer]) !== JSON.stringify(saved[layer]));
      const result = await modelApi.save(path, view.version, changed.map(layer => ({ layer, ...current[layer] })));
      // Moving boxes changes the sheets only, not the schema.
      modelSaved = result.written.some(f => !f.endsWith('.sheets.yaml') && !f.endsWith('.notproject'));
      onSaved(result.model);
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setSaving(false);
      if (modelSaved) scripts?.update();
    }
  };

  const onSheet = useMemo(() => placesOn(place, all, current[place.layer]?.sheets ?? view.sheets[place.layer]), [place, all, current, view]);
  const comments = useMemo(() => (current[place.layer]?.sheets ?? view.sheets[place.layer])?.packages[place.pkg]?.sheets.find(s => s.name === place.sheet)?.comments ?? [],
    [place, current, view]);
  const snap = (v: number) => Math.round(v / GRID) * GRID;

  // ── Making things ──
  /** A new entity, interface or view model where it was drawn; its dialog opens to name it. A comment is there once it has a text. */
  const create = (kind: Drawable, drawn: SheetPlace) => {
    if (kind === 'comment') {
      setTool('select');
      return setCommenting({ index: null, ...drawn, text: '' });
    }
    const cid = nextCid(view, current, place.layer);
    const name = free({ entity: 'NewEntity', interface: 'INewInterface', viewModel: 'NewViewModel' }[kind], all.filter(b => b.namespace === place.pkg).map(b => b.name));
    const namespace = place.pkg === layerNs[place.layer] ? null : place.pkg;
    change(d => {
      if (kind === 'entity') d[place.layer].classes.push({ cid, name, namespace, base: null, mapping: null, table: null, interfaces: [], properties: [] });
      else if (kind === 'viewModel') d[place.layer].viewModels.push({ cid, name, namespace, properties: [], references: [], constructors: [] });
      else d[place.layer].interfaces.push({ cid, name, namespace, external: false, properties: [], references: [] });
      sheetIn(d).classes[name] = drawn;
    });
    setTool('select');
    setDialog({ box: `${place.layer}#${cid}` });
  };

  /** What the connect tools make between two boxes. */
  const connect = (fromId: string, toId: string) => {
    const from = all.find(b => b.id === fromId)!, to = all.find(b => b.id === toId)!;
    const layer = place.layer;
    setTool('select');
    setProblem(null);
    if (tool === 'inherit') {
      if (from.kind !== 'entity' || to.kind !== 'entity' || !from.editable) return setProblem('Inheritance goes from an entity of this project to its base entity.');
      for (let b: Box | undefined = to; b; b = find(all, b.base, b.namespace, 'entity'))
        if (b.id === from.id) return setProblem(`${to.name} derives from ${from.name} already: that would be a cycle.`);
      return change(d => {
        const c = d[from.layer].classes.find(x => x.cid === from.cid)!;
        c.base = nameFrom(from.namespace, to);
        c.mapping = null;
      });
    }
    if (tool === 'implement') {
      if (from.kind !== 'entity' || to.kind !== 'interface' || !from.editable) return setProblem('Drag from an entity of this project to the interface it shall have.');
      if (from.interfaces.includes(to.fullName)) return;
      return change(d => { d[from.layer].classes.find(x => x.cid === from.cid)!.interfaces.push(nameFrom(from.namespace, to)); });
    }
    // An association; from an interface or view model: a reference it has.
    if (to.kind !== 'entity') return setProblem('An association or reference points to an entity, not to an interface or view model.');
    if (from.kind !== 'entity') {
      const kind = from.kind;
      if (!from.editable) return setProblem(`${from.name} belongs to ${from.layer}, a layer this project builds on.`);
      change(d => {
        const i = d[from.layer][kind === 'interface' ? 'interfaces' : 'viewModels'].find(x => x.cid === from.cid)!;
        // Each class with the interface, or the view model, holds one of the other side: required for exactly one.
        const required = isAssociation(tool) && countsOf(tool)[1] === '1';
        i.references.push({ id: Math.max(0, ...i.references.map(r => r.id)) + 1, name: free(to.name, i.references.map(r => r.name)), class: nameFrom(from.namespace, to), required });
      });
      return setDialog({ box: from.id });
    }
    if (!isAssociation(tool)) return;
    const [left, right] = countsOf(tool);
    setDialog({ layer, association: addAssociation(layer, from, to, left, right) });
  };

  /** An association "L : R" in a layer: the entity from holds R of the other, the other holds L of it. An entity to itself: from is the parent. Gives its id. */
  const addAssociation = (layer: string, from: Box, to: Box, left: Count, right: Count) => {
    const ns = layerNs[layer];
    const taken = (box: Box) => [
      ...box.properties.map(p => p.name),
      ...current[layer].associations.flatMap(a => [
        find(all, a.source.class, ns, 'entity')?.id === box.id ? a.source.property : '',
        find(all, a.target.class, ns, 'entity')?.id === box.id ? a.target.property : '',
      ]),
    ];
    const id = nextAssociationId(view, current, layer);
    const self = from.id === to.id;
    // Exactly one of its own kind is what the first object could never have.
    const count = (c: Count) => (self && c === '1' ? '0..1' : c);
    const [toName, fromName] = self ? [right === '*' ? 'Children' : 'Child', 'Parent'] : [right === '*' ? plural(to.name) : to.name, left === '*' ? plural(from.name) : from.name];
    change(d => {
      d[layer].associations.push({
        id,
        source: { class: nameFrom(ns, from), property: free(toName, taken(from)), multiplicity: count(right) },
        target: { class: nameFrom(ns, to), property: free(fromName, taken(to)), multiplicity: count(left) },
      });
    });
    return id;
  };

  /** A box from the tree onto the sheet: placed there, or moved there if it is on it already. */
  const drop = (id: string, x: number, y: number) => {
    const box = all.find(b => b.id === id);
    if (!box || !editable) return;
    change(d => {
      const sheet = sheetIn(d);
      let before: SheetPlace | undefined;
      for (const key of Object.keys(sheet.classes)) if (resolveKey(place.pkg, key) === box.fullName) { before = sheet.classes[key]; delete sheet.classes[key]; }
      sheet.classes[keyOf(place.pkg, box)] = { ...before, x: snap(x), y: snap(y) };
    });
  };

  // ── Drawing ──
  const connecting = editable && connects(tool);
  const computed = useMemo<SheetItem[]>(() => {
    const draggable = editable && tool === 'select';
    return [
      ...comments.map(({ text, ...p }, i): SheetItem => ({ id: commentNode(i), type: 'comment', ...spot(p), draggable, connectable: false, data: { text } })),
      ...onSheet.map(({ box, ...p }): SheetItem => ({ id: box.id, type: 'box', ...spot(p), draggable, data: { box, connecting } })),
    ];
  }, [onSheet, comments, editable, tool, connecting]);
  const [nodes, setNodes, onNodesChange] = useNodesState(computed);
  // What is selected stays so: it is resized in several steps.
  useEffect(() => setNodes(before => {
    const selected = new Set(before.filter(n => n.selected).map(n => n.id));
    return computed.map(n => ({ ...n, selected: selected.has(n.id) }));
  }), [computed, setNodes]);

  const edges = useMemo<Edge[]>(() => {
    const at = new Map(onSheet.map(p => [p.box.id, p]));
    const sides = (a: string, b: string) => (at.get(a)!.x <= at.get(b)!.x ? { sourceHandle: 'sr', targetHandle: 'tl' } : { sourceHandle: 'sl', targetHandle: 'tr' });
    const result: Edge[] = [];
    const add = (id: string, source: Box | undefined, target: Box | undefined, edge: Partial<Edge>) => {
      if (source && target && at.has(source.id) && at.has(target.id))
        result.push({ id, source: source.id, target: target.id, type: 'line', ...sides(source.id, target.id), ...edge });
    };
    // Where the ends of associations were moved to on this sheet.
    const moved = (current[place.layer]?.sheets ?? view.sheets[place.layer])?.packages[place.pkg]?.sheets.find(s => s.name === place.sheet)?.associations;
    const line = (layer: string, id: number): LineData => { const key = associationKey(place.layer, layer, id); return { key, ends: moved?.[key] }; };
    const ends = (source: Multiplicity, target: Multiplicity) => ({ markerStart: marker(target), markerEnd: marker(source) });
    const multiplicity = (m: string): Multiplicity => (m === '*' ? 'Many' : m === '1' ? 'One' : 'ZeroOrOne');
    // Own associations from the drafts (editable), the others from the model; interfaces' references from the interface boxes.
    for (const [layer, draft] of Object.entries(current))
      for (const a of draft.associations)
        add(`a:${layer}:${a.id}`, find(all, a.source.class, layerNs[layer], 'entity'), find(all, a.target.class, layerNs[layer], 'entity'), {
          className: 'er-association', label: names(a.source.property, a.target.property), data: line(layer, a.id),
          ...ends(multiplicity(a.source.multiplicity), multiplicity(a.target.multiplicity)),
        });
    for (const a of view.associations.filter(a => !current[a.layer] && a.target.property !== ''))
      add(`x:${a.layer}:${a.id}`, all.find(b => b.fullName === a.source.class), all.find(b => b.fullName === a.target.class), {
        className: 'er-association', label: names(a.source.property, a.target.property), data: line(a.layer, a.id), ...ends(a.source.multiplicity, a.target.multiplicity),
      });
    for (const { box } of onSheet) {
      for (const r of box.references)
        add(`r:${box.id}:${r.id}`, box, all.find(b => b.fullName === r.target), {
          className: 'er-reference', label: r.name, ...ends(r.required ? 'One' : 'ZeroOrOne', 'Many'),
        });
      add(`b:${box.id}`, box, all.find(b => b.fullName === box.base), { className: 'er-inheritance', markerEnd: 'er-base' });
      for (const i of box.interfaces)
        add(`i:${box.id}:${i}`, box, all.find(b => b.fullName === i), { className: 'er-implements', markerEnd: 'er-base' });
    }
    return result;
  }, [onSheet, view, all, current, layerNs, place]);

  /** An association's end where it was dragged to; null: placed by the designer again. */
  const moveEnd: MoveEnd = (key, end, to) => change(d => {
    const { associations } = sheetIn(d);
    const ends: SheetAssociation = { ...(associations[key] ?? { source: null, target: null }), [end]: to };
    if (ends.source || ends.target) associations[key] = ends;
    else delete associations[key];
  });

  // ── Editing ──
  const editBox = (box: Box) => <T,>(step: (x: T) => void) => change(d => {
    step(declaredOf(d[box.layer], box.kind).find(c => c.cid === box.cid) as T);
  });
  const takeOff = (box: Box) => change(d => {
    const sheet = sheetIn(d);
    for (const key of Object.keys(sheet.classes)) if (resolveKey(place.pkg, key) === box.fullName) delete sheet.classes[key];
  });

  const openItem = (id: string) => {
    const index = commentIndex(id);
    if (index === null) setDialog({ box: id });
    else if (editable) setCommenting({ index, ...comments[index] });
  };
  /** Moves a box or comment; with a size in to, resizes it, too. */
  const moveItem: PlaceItem = (id, to) => change(d => {
    const index = commentIndex(id), sheet = sheetIn(d);
    if (index === null) {
      const key = keyOf(place.pkg, all.find(b => b.id === id)!);
      sheet.classes[key] = { ...sheet.classes[key], ...to };
    } else Object.assign(sheet.comments[index], to);
  });
  const writeComment = ({ index, ...comment }: Commenting, text: string) => {
    if (index === null || text !== comments[index].text)
      change(d => {
        const list = sheetIn(d).comments;
        if (index === null) list.push({ ...comment, text });
        else list[index].text = text;
      });
    setCommenting(null);
  };
  const removeComment = (index: number) => { change(d => { sheetIn(d).comments.splice(index, 1); }); setCommenting(null); };

  const dialogBox = dialog && 'box' in dialog ? all.find(b => b.id === dialog.box) : undefined;
  const dialogAssociation = dialog && 'association' in dialog ? current[dialog.layer]?.associations.find(a => a.id === dialog.association) : undefined;
  const boxActions = (box: Box) => ({
    onRename: (name: string) => change(d => renameBox(d, all, layerNs, box, name)),
    onRemove: () => { change(d => removeBox(d, all, layerNs, box)); setDialog(null); },
    onTakeOff: () => { takeOff(box); setDialog(null); },
    onSheet: editable && onSheet.some(p => p.box.id === box.id),
    onOpen: (id: string) => setDialog({ box: id }),
  });

  /** What the own layers add to an entity, or can: those above its layer (one at least per layer, empty until something is added). */
  const extensionsTo = (box: Box): Extension[] => {
    const layers = view.layers.map(l => l.name);
    return box.kind !== 'entity' ? [] : ownLayers.flatMap(layer => {
      const has = extensionsOf(current, all, layer, layerNs[layer], box);
      const lists = has.length || layers.indexOf(layer) <= layers.indexOf(box.layer) ? has.map(e => e.properties) : [[]];
      const declared = box.layer === layer ? current[layer].classes.find(c => c.cid === box.cid)!.properties : [];
      const used = [...lists.flat(), ...declared].map(p => p.id);
      return lists.map((properties, at) => ({
        key: `${layer}:${at}`, layer, properties, used,
        onEdit: (step: (list: PropertyDefinition[]) => void) => change(d => editExtension(d, all, layer, layerNs[layer], box, at, step)),
      }));
    });
  };

  /** An entity's associations: those of the own layers as they are being edited, the others from the model. */
  const associationsOf = (box: Box): EntityAssociation[] => {
    const result: EntityAssociation[] = [];
    const count = (m: Multiplicity) => (m === 'Many' ? '*' : m === 'One' ? '1' : '0..1');
    for (const [layer, draft] of Object.entries(current))
      for (const a of draft.associations) {
        const source = find(all, a.source.class, layerNs[layer], 'entity'), target = find(all, a.target.class, layerNs[layer], 'entity');
        for (const [mine, other, otherBox] of [[a.source, a.target, target], [a.target, a.source, source]] as const)
          if ((mine === a.source ? source : target)?.id === box.id)
            result.push({ key: `a:${layer}:${a.id}:${mine === a.source}`, layer, id: a.id, editable: true,
              mine: { property: mine.property, count: mine.multiplicity }, other: { box: otherBox, name: other.class, property: other.property, count: other.multiplicity } });
      }
    for (const a of view.associations.filter(a => !current[a.layer]))
      for (const [mine, other] of [[a.source, a.target], [a.target, a.source]] as const)
        if (mine.class === box.fullName && mine.property !== '')
          result.push({ key: `x:${a.layer}:${a.id}:${mine === a.source}`, layer: a.layer, id: a.id, editable: false,
            mine: { property: mine.property, count: count(mine.multiplicity) },
            other: { box: all.find(b => b.fullName === other.class), name: other.class, property: other.property, count: count(other.multiplicity) } });
    return result;
  };

  // ── Sheets ──
  const sheetsOf = (layer: string) => (current[layer]?.sheets ?? view.sheets[layer])?.packages ?? {};
  const sheetNames = (layer: string, pkg: string) => sheetsOf(layer)[pkg]?.sheets.map(s => s.name) ?? [];
  /** A package has any number of sheets; the grid it shows without one stays, as its first sheet. */
  const newSheet = (layer: string, pkg: string) => {
    const grid = sheetNames(layer, pkg).length ? [] : placesOn({ layer, pkg, sheet: null }, all, undefined);
    setNaming({
      title: `New sheet in ${pkg}`, value: '', taken: grid.length ? [AUTO] : sheetNames(layer, pkg), done: name => {
        change(d => {
          const { sheets } = d[layer].sheets.packages[pkg] ??= { sheets: [] };
          if (grid.length) sheets.push({ name: AUTO, classes: Object.fromEntries(grid.map(p => [keyOf(pkg, p.box), { x: p.x, y: p.y }])), associations: {}, comments: [] });
          sheets.push({ name, classes: {}, associations: {}, comments: [] });
        });
        setPlace({ layer, pkg, sheet: name });
      },
    });
  };
  /** A new package has a first sheet at once: without one, or a type, nothing of it would be saved. */
  const newPackage = (layer: string, parent: string) => setNaming({
    title: `New package in ${parent}`, value: '', isPackage: true,
    // What the layer has already, and the types: a namespace cannot be called like a type next to it.
    taken: [layerNs[layer], ...all.filter(b => b.layer === layer).map(b => b.namespace), ...Object.keys(sheetsOf(layer)), ...all.map(b => b.fullName)]
      .filter(n => n.startsWith(`${parent}.`)).map(n => n.slice(parent.length + 1)),
    done: name => {
      const pkg = fullName(parent, name);
      change(d => { d[layer].sheets.packages[pkg] = { sheets: [{ name: AUTO, classes: {}, associations: {}, comments: [] }] }; });
      setPlace({ layer, pkg, sheet: AUTO });
    },
  });
  const renameSheet = (layer: string, pkg: string, old: string) => setNaming({
    title: 'Rename the sheet', value: old, taken: sheetNames(layer, pkg), done: name => {
      change(d => { d[layer].sheets.packages[pkg].sheets.find(s => s.name === old)!.name = name; });
      setPlace({ layer, pkg, sheet: name });
    },
  });
  const removeSheet = (layer: string, pkg: string, name: string) => {
    change(d => {
      const { packages } = d[layer].sheets;
      packages[pkg].sheets = packages[pkg].sheets.filter(s => s.name !== name);
      // An empty package goes with its last sheet.
      if (!packages[pkg].sheets.length) delete packages[pkg];
    });
    setPlace({ layer, pkg, sheet: sheetNames(layer, pkg).find(s => s !== name) ?? null });
  };

  return (
    <div className="er-designer">
      <Toolbox tool={tool} setTool={setTool} editable={editable} />

      <div className="er-main">
        <Group className="er-toolbar" gap="xs" px="xs" py={6} justify="space-between" wrap="nowrap">
          <Group gap="xs" wrap="nowrap">
            <Text fw={500} size="sm">{place.pkg} › {place.sheet ?? AUTO}</Text>
            <Text size="xs" c="dimmed">Layer {place.layer}</Text>
            {!editable && <Badge size="sm" variant="light" color="gray">read only</Badge>}
          </Group>
          <Group gap="xs" wrap="nowrap">
            {scripts && (
              <Tooltip multiline maw={320} label="Creates an update script if the schema changed. Saving does this too.">
                <Button size="xs" variant="subtle" disabled={dirty || saving} loading={scripts.running} onClick={() => scripts.update(true)}>Update schema</Button>
              </Tooltip>
            )}
            <Button size="xs" variant="subtle" disabled={history.at === 0} onClick={() => setHistory({ ...history, at: history.at - 1 })}>Undo</Button>
            <Button size="xs" variant="subtle" disabled={history.at === history.list.length - 1} onClick={() => setHistory({ ...history, at: history.at + 1 })}>Redo</Button>
            <Button size="xs" disabled={!dirty} loading={saving} onClick={() => void save()}>{dirty ? 'Save' : 'Saved'}</Button>
          </Group>
        </Group>
        {outdated && latest && <OutdatedNotice onTake={() => onSaved(latest)} />}
        {problem && <Alert color="red" withCloseButton onClose={() => setProblem(null)} m="xs">{problem}</Alert>}
        <MoveEndContext value={editable && tool === 'select' ? moveEnd : null}><ResizeContext value={editable && tool === 'select' ? moveItem : null}>
          <Canvas key={sheetKey(place)} viewport={shown.viewports.get(sheetKey(place))} onViewport={v => { shown.viewports.set(sheetKey(place), v); }} nodes={nodes} edges={edges} onNodesChange={onNodesChange}
            tool={editable ? tool : 'select'} connecting={connecting}
            onCreate={create} onConnect={connect} onDrop={drop}
            onOpen={openItem}
            onOpenEdge={id => { const [kind, layer, a] = id.split(':'); if (kind === 'a') setDialog({ layer, association: Number(a) }); }}
            onMoved={moveItem} />
        </ResizeContext></MoveEndContext>
      </div>

      <Tree view={view} all={all} place={place} setPlace={setPlace} sheetsOf={sheetsOf} own={ownLayers}
        onOpen={id => setDialog({ box: id })} onNewSheet={newSheet} onNewPackage={newPackage} onRenameSheet={renameSheet} onRemoveSheet={removeSheet} />

      <Modal opened={!!dialogBox || !!dialogAssociation} onClose={() => setDialog(null)} size="xl"
        title={dialogBox ? dialogBox.fullName : dialogAssociation ? `${dialogAssociation.source.class} – ${dialogAssociation.target.class}` : ''}>
        {dialogBox && !dialogBox.editable && <ForeignDialog box={dialogBox} types={view.types} extensions={extensionsTo(dialogBox)} />}
        {dialogBox?.editable && dialogBox.kind === 'entity' && (
          <EntityDialog key={dialogBox.id} box={dialogBox} all={all} types={view.types} layerNamespace={layerNs[dialogBox.layer]}
            interfaces={all.filter(b => b.kind === 'interface').map(b => b.fullName).sort()}
            extensions={extensionsTo(dialogBox)} associations={associationsOf(dialogBox)} derived={all.filter(b => b.base === dialogBox.fullName)}
            onOpenAssociation={(layer, id) => setDialog({ layer, association: id })}
            onRemoveAssociation={(layer, id) => change(d => removeAssociations(d, layer, a => a.id === id))}
            onAddAssociation={(other, left, right) => addAssociation(dialogBox.layer, dialogBox, all.find(b => b.id === other)!, left, right)}
            definition={current[dialogBox.layer].classes.find(c => c.cid === dialogBox.cid)!} onEdit={editBox(dialogBox)} {...boxActions(dialogBox)} />
        )}
        {dialogBox?.editable && dialogBox.kind === 'interface' && (
          <InterfaceDialog key={dialogBox.id} box={dialogBox} all={all} types={view.types} layerNamespace={layerNs[dialogBox.layer]}
            implementers={all.filter(b => b.interfaces.includes(dialogBox.fullName))}
            onAddImplementer={id => { const c = all.find(b => b.id === id)!; change(d => { d[c.layer].classes.find(x => x.cid === c.cid)!.interfaces.push(nameFrom(c.namespace, dialogBox)); }); }}
            onRemoveImplementer={c => change(d => {
              const declared = d[c.layer].classes.find(x => x.cid === c.cid)!;
              declared.interfaces = declared.interfaces.filter(n => find(all, n, c.namespace, 'interface')?.id !== dialogBox.id);
            })}
            definition={current[dialogBox.layer].interfaces.find(i => i.cid === dialogBox.cid)!} onEdit={editBox(dialogBox)} {...boxActions(dialogBox)} />
        )}
        {dialogBox?.editable && dialogBox.kind === 'viewModel' && (
          <ViewModelDialog key={dialogBox.id} box={dialogBox} all={all} types={view.types} layerNamespace={layerNs[dialogBox.layer]}
            definition={current[dialogBox.layer].viewModels.find(v => v.cid === dialogBox.cid)!} onEdit={editBox(dialogBox)} {...boxActions(dialogBox)} />
        )}
        {dialogAssociation && dialog && 'layer' in dialog && (
          <AssociationDialog key={dialogAssociation.id} association={dialogAssociation}
            onEdit={step => change(d => step(d[dialog.layer].associations.find(a => a.id === dialog.association)!))}
            onRemove={() => { change(d => removeAssociations(d, dialog.layer, (a: AssociationDefinition) => a.id === dialog.association)); setDialog(null); }} />
        )}
      </Modal>

      <Modal opened={naming != null} onClose={() => setNaming(null)} title={naming?.title}>
        {naming && <NameForm value={naming.value} taken={naming.taken} isPackage={naming.isPackage}
          onDone={name => { naming.done(name); setNaming(null); }} />}
      </Modal>

      <Modal opened={commenting != null} onClose={() => setCommenting(null)} title={commenting?.index === null ? 'New comment' : 'Comment'}>
        {commenting && <CommentForm value={commenting.text} onDone={text => writeComment(commenting, text)}
          onRemove={commenting.index === null ? undefined : () => removeComment(commenting.index!)} />}
      </Modal>
    </div>
  );
}

// ── Tools ─────────────────────────────────────────────────────────────────────

const TOOLS: { tool: Tool; label: string; icon: ReactNode }[] = [
  { tool: 'select', label: 'Select', icon: <path d="M5 3l12 8-5 1 3 6-2 1-3-6-4 4z" fill="currentColor" /> },
  { tool: 'entity', label: 'Entity', icon: <><rect x="3" y="5" width="16" height="13" rx="1.5" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M3 9h16" stroke="currentColor" strokeWidth="1.6" /></> },
  { tool: 'interface', label: 'Interface', icon: <><rect x="3" y="5" width="16" height="13" rx="1.5" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M8.5 8.5h5M11 8.5v6M8.5 14.5h5" stroke="currentColor" strokeWidth="1.4" /></> },
  { tool: 'viewModel', label: 'View model', icon: <><rect x="3" y="5" width="16" height="13" rx="4" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M6 9.5h3M11 9.5h5M6 13.5h3M11 13.5h5" stroke="currentColor" strokeWidth="1.4" /></> },
  { tool: 'comment', label: 'Comment', icon: <><rect x="3" y="5" width="16" height="13" rx="1.5" fill="none" stroke="currentColor" strokeWidth="1.6" /><path d="M6 9.5h10M6 13.5h6" stroke="currentColor" strokeWidth="1.4" /></> },
  ...ASSOCIATIONS.map(([left, right]) => ({
    tool: `association ${left} ${right}` as Tool, label: `${COUNT_TEXT[left]} : ${COUNT_TEXT[right]}`,
    icon: <><path d="M3 11h16" stroke="currentColor" strokeWidth="1.4" />{end(left, 'left')}{end(right, 'right')}</>,
  })),
  { tool: 'inherit', label: 'Inheritance', icon: <><path d="M2 11h11" stroke="currentColor" strokeWidth="1.6" /><path d="M13 6l7 5-7 5z" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinejoin="round" /></> },
  // Only the line is dashed: the triangle stays whole.
  { tool: 'implement', label: 'Implements', icon: <><path d="M2 11h11" stroke="currentColor" strokeWidth="1.6" strokeDasharray="2.5 2" /><path d="M13 6l7 5-7 5z" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinejoin="round" /></> },
];

/** An ER end in a tool's icon: a bar for one, a circle and a bar for none or one, a crow's foot for many; at the box (x 2 or 20). */
function end(count: Count, side: 'left' | 'right') {
  const at = (x: number) => (side === 'left' ? x : 22 - x);
  const line = { fill: 'none', stroke: 'currentColor', strokeWidth: 1.4 };
  if (count === '*') return <path d={`M${at(7)} 11L${at(2)} 6.5M${at(7)} 11L${at(2)} 15.5`} {...line} />;
  if (count === '1') return <path d={`M${at(4)} 7v8M${at(6.5)} 7v8`} {...line} />;
  return <><path d={`M${at(4)} 7v8`} {...line} /><circle cx={at(8.5)} cy={11} r={2.2} {...line} fill="var(--mantine-color-body)" /></>;
}

function Toolbox({ tool, setTool, editable }: { tool: Tool; setTool: (t: Tool) => void; editable: boolean }) {
  return (
    <div className="er-toolbox">
      {TOOLS.map((t, i) => (
        <Tooltip key={t.tool} label={t.label} position="right">
          <ActionIcon size="lg" variant={tool === t.tool ? 'filled' : 'subtle'} color={t.tool === 'interface' ? 'green' : t.tool === 'viewModel' ? 'violet' : t.tool === 'comment' ? 'orange' : 'blue'}
            disabled={!editable && t.tool !== 'select'} aria-label={t.label} onClick={() => setTool(t.tool)}
            // A gap between drawing, associations and the other connections.
            mt={i > 0 && connects(t.tool) !== connects(TOOLS[i - 1].tool) || (t.tool === 'inherit') ? 'sm' : undefined}>
            <svg width="22" height="22" viewBox="0 0 22 22">{t.icon}</svg>
          </ActionIcon>
        </Tooltip>
      ))}
    </div>
  );
}

// ── The sheet ─────────────────────────────────────────────────────────────────

interface BoxData extends Record<string, unknown> { box: Box; connecting: boolean }
interface CommentData extends Record<string, unknown> { text: string }
/** What is on a sheet: boxes and comments. */
type SheetItem = Node<BoxData, 'box'> | Node<CommentData, 'comment'>;
/** A place as a node has it. */
const spot = ({ x, y, width, height }: SheetPlace) => ({ position: { x, y }, width: width ?? undefined, height: height ?? undefined });
type PlaceItem = (id: string, to: SheetPlace) => void;
/** Resizes what is on the sheet; null: the sheet is not to be changed now. */
const ResizeContext = createContext<PlaceItem | null>(null);

function Canvas({ viewport, onViewport, nodes, edges, onNodesChange, tool, connecting, onCreate, onConnect, onDrop, onOpen, onOpenEdge, onMoved }: {
  /** The part in view when the sheet was shown last; none: all of it is fitted in, once. */
  viewport: Viewport | undefined; onViewport: (v: Viewport) => void;
  nodes: SheetItem[]; edges: Edge[]; onNodesChange: Parameters<typeof ReactFlow<SheetItem>>[0]['onNodesChange'];
  tool: Tool; connecting: boolean;
  onCreate: (kind: Drawable, drawn: SheetPlace) => void; onConnect: (from: string, to: string) => void; onDrop: (id: string, x: number, y: number) => void;
  onOpen: (id: string) => void; onOpenEdge: (id: string) => void; onMoved: PlaceItem;
}) {
  const flow = useReactFlow();
  const [start] = useState(viewport);
  const [drawn, setDrawn] = useState<{ x0: number; y0: number; x1: number; y1: number } | null>(null);
  const area = useRef<HTMLDivElement>(null);
  const drawing = tool === 'entity' || tool === 'interface' || tool === 'viewModel' || tool === 'comment';
  const local = (e: React.PointerEvent) => { const r = area.current!.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; };

  return (
    <div className={`er-canvas${connecting ? ' er-connecting' : ''}`} ref={area}
      onDragOver={e => { if (e.dataTransfer.types.includes(DRAG_TYPE)) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } }}
      onDrop={e => {
        const id = e.dataTransfer.getData(DRAG_TYPE);
        if (!id) return;
        e.preventDefault();
        const p = flow.screenToFlowPosition({ x: e.clientX, y: e.clientY });
        onDrop(id, p.x - 20, p.y - 12);
      }}>
      <Markers />
      <ReactFlow nodes={nodes} edges={edges} nodeTypes={nodeTypes} edgeTypes={edgeTypes} onNodesChange={onNodesChange}
        onNodeDoubleClick={(_, n) => onOpen(n.id)} onEdgeDoubleClick={(_, e) => onOpenEdge(e.id)}
        onNodeDragStop={(_, n) => onMoved(n.id, { x: Math.round(n.position.x), y: Math.round(n.position.y) })}
        nodesConnectable={connecting} connectionMode={ConnectionMode.Loose} connectionRadius={60}
        onConnect={c => c.source && c.target && onConnect(c.source, c.target)}
        // Back on the box it started from is no connection to React Flow: an association of the entity with itself. A click that shakes a little is none.
        connectionDragThreshold={4}
        onConnectEnd={(_, { fromNode, toNode }) => { if (isAssociation(tool) && fromNode && fromNode.id === toNode?.id) onConnect(fromNode.id, toNode.id); }}
        zoomOnDoubleClick={false} snapToGrid snapGrid={[GRID, GRID]} defaultViewport={start} fitView={!start} fitViewOptions={{ maxZoom: 1 }} minZoom={0.2} deleteKeyCode={null}>
        <Background gap={GRID} />
        <Controls showInteractive={false} />
        <KeepViewport onChange={onViewport} />
      </ReactFlow>
      {drawing && (
        <div className="er-draw"
          onPointerDown={e => { e.currentTarget.setPointerCapture(e.pointerId); const p = local(e); setDrawn({ x0: p.x, y0: p.y, x1: p.x, y1: p.y }); }}
          onPointerMove={e => { if (drawn) { const p = local(e); setDrawn({ ...drawn, x1: p.x, y1: p.y }); } }}
          onPointerUp={e => {
            if (!drawn) return;
            const r = area.current!.getBoundingClientRect();
            // Both corners on the grid; a mere click gives no size: the default one.
            const from = flow.screenToFlowPosition({ x: r.left + Math.min(drawn.x0, drawn.x1), y: r.top + Math.min(drawn.y0, drawn.y1) });
            const to = flow.screenToFlowPosition({ x: r.left + Math.max(drawn.x0, drawn.x1), y: r.top + Math.max(drawn.y0, drawn.y1) });
            const width = to.x - from.x, height = to.y - from.y;
            setDrawn(null);
            onCreate(tool, { ...from, width: width ? Math.max(MIN_WIDTH, width) : null, height: height || null });
            e.stopPropagation();
          }}>
          {drawn && <div className={`er-drawn er-drawn-${tool}`} style={{
            left: Math.min(drawn.x0, drawn.x1), top: Math.min(drawn.y0, drawn.y1), width: Math.abs(drawn.x1 - drawn.x0), height: Math.abs(drawn.y1 - drawn.y0),
          }} />}
        </div>
      )}
    </div>
  );
}

/** Tells which part of the sheet is in view, whenever that changes. */
function KeepViewport({ onChange }: { onChange: (v: Viewport) => void }) {
  const { x, y, zoom } = useViewport();
  // eslint-disable-next-line react-hooks/exhaustive-deps -- onChange is given anew each render
  useEffect(() => { onChange({ x, y, zoom }); }, [x, y, zoom]);
  return null;
}

const marker = (m: Multiplicity) => `er-${m.toLowerCase()}`;

/** ER ends: crow's foot for many, a bar for one, a circle and a bar for none or one; a hollow triangle at a base or interface. */
function Markers() {
  const line = { fill: 'none', stroke: 'var(--mantine-color-gray-6)', strokeWidth: 1.5 };
  const common = { viewBox: '0 0 20 20', markerWidth: 20, markerHeight: 20, refX: 19, refY: 10, orient: 'auto-start-reverse', markerUnits: 'userSpaceOnUse' } as const;
  return (
    <svg style={{ position: 'absolute', width: 0, height: 0 }}>
      <defs>
        <marker id="er-many" {...common}><path d="M6,10 L19,2 M6,10 L19,18 M6,10 L19,10 M4,3 L4,17" {...line} /></marker>
        <marker id="er-one" {...common}><path d="M10,3 L10,17 M14,3 L14,17" {...line} /></marker>
        <marker id="er-zeroorone" {...common}><circle cx={7} cy={10} r={4} {...line} fill="var(--mantine-color-body)" /><path d="M15,3 L15,17" {...line} /></marker>
        <marker id="er-base" {...common} markerWidth={18} markerHeight={18}><path d="M2,2 L19,10 L2,18 Z" {...line} fill="var(--mantine-color-body)" /></marker>
      </defs>
    </svg>
  );
}

/** A box: the interfaces it has above its name, then a row per property (required ●, name, type). */
function BoxNode({ id, data, selected }: NodeProps<Node<BoxData, 'box'>>) {
  const { box, connecting } = data;
  const short = (n: string) => n.split('.').pop();
  return (
    <><div className={`er-box er-${box.kind}${box.editable ? '' : ' er-foreign'}${selected ? ' er-selected' : ''}`}>
      <Handle type="target" position={Position.Left} id="tl" isConnectable={false} />
      <Handle type="target" position={Position.Right} id="tr" isConnectable={false} />
      <Handle type="source" position={Position.Left} id="sl" isConnectable={false} />
      <Handle type="source" position={Position.Right} id="sr" isConnectable={false} />
      {/* While connecting, the whole box is where a connection starts and ends. */}
      {connecting && <Handle type="source" position={Position.Top} id="all" className="er-handle-all" />}
      <div className="er-head" title={box.fullName}>
        {box.kind === 'interface' && <div className="er-stereotype">«interface»</div>}
        {box.kind === 'viewModel' && <div className="er-stereotype">«view model»</div>}
        {box.interfaces.length > 0 && <div className="er-stereotype" title={box.interfaces.join(', ')}>«{box.interfaces.map(short).join(', ')}»</div>}
        <span className="er-name">{box.name}</span>
        {box.base && <span className="er-base"> : {short(box.base)}</span>}
      </div>
      <table className="er-properties">
        <tbody>
          {box.properties.map(p => (
            <tr key={`${p.from}-${p.name}`} className={p.from ? 'er-inherited' : undefined} title={p.from ? `from ${p.from}` : undefined}>
              <td className="er-required">{p.required ? '●' : '○'}</td>
              <td>{p.name}</td>
              <td className="er-type">{typeText(p)}</td>
            </tr>
          ))}
          {box.references.map(r => (
            <tr key={`r-${r.id}`} className="er-reference-row">
              <td className="er-required">{r.required ? '●' : '○'}</td>
              <td>{r.name}</td>
              <td className="er-type">→ {r.target ? short(r.target) : '?'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
    <Resizer id={id} selected={selected} /></>
  );
}

/** A comment: nothing but its text. */
function CommentNode({ id, data, selected }: NodeProps<Node<CommentData, 'comment'>>) {
  return <><div className={`er-comment${selected ? ' er-selected' : ''}`}>{data.text}</div><Resizer id={id} selected={selected} /></>;
}

/** What a selected box or comment is resized with: at its sides and corners, never smaller than its content. */
function Resizer({ id, selected }: { id: string; selected: boolean }) {
  const resize = useContext(ResizeContext);
  const node = useRef<HTMLElement | null>(null);
  const resized = useRef(false);
  const [minHeight, setMinHeight] = useState(GRID);
  /** How high the content alone is, at the width it has now. */
  const contentHeight = () => {
    const { style } = node.current!, height = style.height;
    style.height = 'auto';
    const content = node.current!.offsetHeight;
    style.height = height;
    return content;
  };
  if (!resize) return null;
  return (
    <NodeResizer isVisible={selected} minWidth={MIN_WIDTH} minHeight={minHeight}
      onResizeStart={e => {
        node.current = (e.sourceEvent.target as Element).closest<HTMLElement>('.react-flow__node');
        resized.current = false;
        setMinHeight(contentHeight());
      }}
      onResize={() => { resized.current = true; setMinHeight(contentHeight()); }}
      onResizeEnd={(_, to) => {
        // Only pressed: nothing to undo. As small as its content: it goes on following that.
        if (!resized.current) return;
        const height = Math.round(to.height);
        resize(id, { x: Math.round(to.x), y: Math.round(to.y), width: Math.round(to.width), height: height > contentHeight() ? height : null });
      }} />
  );
}

const nodeTypes = { box: BoxNode, comment: CommentNode };

/** An association's label: the names of its two ends, one below the other, so it fits between boxes next to each other. */
const names = (source: string, target: string) => <><div>{source} /</div><div>{target}</div></>;

/** An association's line: its key on the sheet, and its ends that were moved. */
interface LineData extends Record<string, unknown> { key: string; ends: SheetAssociation | undefined }
type MoveEnd = (key: string, end: 'source' | 'target', to: SheetEnd | null) => void;
/** Moves an association's end; null: the sheet is not to be changed now. */
const MoveEndContext = createContext<MoveEnd | null>(null);

/** Ends move in half steps of the grid, so those of boxes next to each other can be level; they stay clear of the corners. */
const END_STEP = GRID / 2;
/** Lines end this far outside of a box, as they do at its handles. */
const END_GAP = 3;
const sizeOf = (node: InternalNode) => ({ w: node.measured.width ?? 0, h: node.measured.height ?? 0 });
const along = (at: number, length: number) => Math.round(Math.max(END_STEP, Math.min(length - END_STEP, at)));

/** Where a moved end is on the sheet: on the box even if that has become smaller. */
function endPoint(node: InternalNode, { side, at }: SheetEnd) {
  const { x, y } = node.internals.positionAbsolute, { w, h } = sizeOf(node);
  switch (side) {
    case 'Left': return { x: x - END_GAP, y: y + along(at, h), position: Position.Left };
    case 'Right': return { x: x + w + END_GAP, y: y + along(at, h), position: Position.Right };
    case 'Top': return { x: x + along(at, w), y: y - END_GAP, position: Position.Top };
    case 'Bottom': return { x: x + along(at, w), y: y + h + END_GAP, position: Position.Bottom };
  }
}

/** The place on a box's border nearest to a point of the sheet. */
function nearestEnd(node: InternalNode, point: { x: number; y: number }): SheetEnd {
  const { w, h } = sizeOf(node);
  const x = point.x - node.internals.positionAbsolute.x, y = point.y - node.internals.positionAbsolute.y;
  const inX = Math.max(0, Math.min(w, x)), inY = Math.max(0, Math.min(h, y));
  const step = (at: number, length: number) => along(Math.round(at / END_STEP) * END_STEP, length);
  const sides: [number, SheetEnd][] = [
    [Math.hypot(x, y - inY), { side: 'Left', at: step(inY, h) }],
    [Math.hypot(x - w, y - inY), { side: 'Right', at: step(inY, h) }],
    [Math.hypot(x - inX, y), { side: 'Top', at: step(inX, w) }],
    [Math.hypot(x - inX, y - h), { side: 'Bottom', at: step(inX, w) }],
  ];
  return sides.reduce((a, b) => (b[0] < a[0] ? b : a))[1];
}

/** Where the line of an entity's association with itself has its ends until they are moved: on top, clear of the lines to other boxes at its sides. */
const loopEnd = (end: 'source' | 'target', node: InternalNode): SheetEnd => ({ side: 'Top', at: sizeOf(node).w - (end === 'source' ? 3 : 1) * GRID });

/** What an association's end is dragged with. */
function EndGrip({ node, x, y, position, selected, onDrag, onDrop, onReset }: {
  node: InternalNode; x: number; y: number; position: Position; selected: boolean;
  onDrag: (to: SheetEnd | null) => void; onDrop: (to: SheetEnd) => void; onReset: () => void;
}) {
  const flow = useReactFlow();
  const [from, setFrom] = useState<{ x: number; y: number } | null>(null);
  const [to, setTo] = useState<SheetEnd | null>(null);
  const stop = () => { setFrom(null); setTo(null); onDrag(null); };
  // Over the line's end, outside of the box.
  const dx = position === Position.Left ? -6 : position === Position.Right ? 6 : 0, dy = position === Position.Top ? -6 : position === Position.Bottom ? 6 : 0;
  return (
    <div className={`er-end nodrag nopan${selected ? ' er-end-selected' : ''}${to ? ' er-end-moving' : ''}`}
      title="Drag along the box; double-click: placed automatically again"
      style={{ transform: `translate(-50%, -50%) translate(${x + dx}px, ${y + dy}px)` }}
      onPointerDown={e => { if (e.button === 0) { e.stopPropagation(); e.currentTarget.setPointerCapture(e.pointerId); setFrom({ x: e.clientX, y: e.clientY }); } }}
      onPointerMove={e => {
        // A click that shakes a little is no drag.
        if (!from || (!to && Math.hypot(e.clientX - from.x, e.clientY - from.y) < 4)) return;
        const next = nearestEnd(node, flow.screenToFlowPosition({ x: e.clientX, y: e.clientY }, { snapToGrid: false }));
        setTo(next);
        onDrag(next);
      }}
      onPointerUp={() => { if (to) onDrop(to); stop(); }}
      onPointerCancel={stop}
      onDoubleClick={e => { e.stopPropagation(); onReset(); }} />
  );
}

/**
 * A line between two boxes, from side to side or where its ends were moved to; its label is over the line (clear of its ends) and in front of the boxes, so one
 * wider than the gap between them stays readable.
 */
function LineEdge({ id, source, target, sourceX, sourceY, sourcePosition, targetX, targetY, targetPosition, markerStart, markerEnd, label, selected, data }: EdgeProps<Edge<Partial<LineData>>>) {
  const moveEnd = useContext(MoveEndContext);
  const [dragged, setDragged] = useState<{ end: 'source' | 'target'; to: SheetEnd } | null>(null);
  const nodes = { source: useInternalNode(source), target: useInternalNode(target) };
  const at = (end: 'source' | 'target', x: number, y: number, position: Position) => {
    const node = nodes[end];
    if (!node) return { x, y, position };
    const moved = dragged?.end === end ? dragged.to : data?.ends?.[end] ?? (source === target ? loopEnd(end, node) : undefined);
    return moved ? endPoint(node, moved) : { x, y, position };
  };
  const ends = { source: at('source', sourceX, sourceY, sourcePosition), target: at('target', targetX, targetY, targetPosition) };
  const [path, x, y] = getSmoothStepPath({
    sourceX: ends.source.x, sourceY: ends.source.y, sourcePosition: ends.source.position,
    targetX: ends.target.x, targetY: ends.target.y, targetPosition: ends.target.position,
  });
  const key = data?.key;
  return (
    <>
      <BaseEdge id={id} path={path} markerStart={markerStart} markerEnd={markerEnd} />
      {label && (
        <EdgeLabelRenderer>
          <div className="er-edge-label nodrag nopan" style={{ transform: `translate(-50%, -100%) translate(${x}px, ${y - 10}px)` }}>{label}</div>
        </EdgeLabelRenderer>
      )}
      {moveEnd && key && (
        <EdgeLabelRenderer>
          {(['source', 'target'] as const).map(end => nodes[end] && (
            <EndGrip key={end} node={nodes[end]} {...ends[end]} selected={!!selected}
              onDrag={to => setDragged(to && { end, to })} onDrop={to => moveEnd(key, end, to)}
              onReset={() => { if (data?.ends?.[end]) moveEnd(key, end, null); }} />
          ))}
        </EdgeLabelRenderer>
      )}
    </>
  );
}

const edgeTypes = { line: LineEdge };

// ── The tree: the namespaces of all layers (nested), in each its interfaces, entities, view models and sheets ─

/** A sheet of a namespace, in the layer whose file has it; name null: the grid of a package without sheets. */
interface SheetNode { layer: string; name: string | null }

/** A namespace: its last part, the layers that have something in it, its sheets and types, the namespaces below it. */
interface NsNode { name: string; ns: string; layers: string[]; sheets: SheetNode[]; types: Box[]; children: NsNode[] }

/** What a layer has in a namespace: its sheets' names (none: its types show in a grid). */
interface Package { layer: string; ns: string; sheets: string[] }

/** The namespaces as a tree, each part a node (Not → Modules → Security); filtered, only what matches and the way to it. */
function namespaces(packages: Package[], types: Box[], hit: (text: string) => boolean): NsNode[] {
  const root: NsNode = { name: '', ns: '', layers: [], sheets: [], types: [], children: [] };
  const nodeOf = (ns: string) => ns.split('.').reduce((node, part, i, parts) => {
    const full = parts.slice(0, i + 1).join('.');
    let child = node.children.find(c => c.ns === full);
    if (!child) node.children.push(child = { name: part, ns: full, layers: [], sheets: [], types: [], children: [] });
    return child;
  }, root);
  for (const { layer, ns, sheets } of packages) {
    const node = nodeOf(ns);
    node.layers.push(layer);
    node.sheets.push(...(sheets.length ? sheets : [null]).map(name => ({ layer, name })));
  }
  for (const type of types) nodeOf(type.namespace).types.push(type);
  const keep = (node: NsNode, shown: boolean): NsNode | null => {
    const whole = shown || hit(node.name);
    const children = node.children.map(c => keep(c, whole)).filter((c): c is NsNode => c != null).sort((a, b) => a.name.localeCompare(b.name));
    const sheets = node.sheets.filter(s => whole || hit(s.name ?? AUTO)).sort((a, b) => (a.name ?? AUTO).localeCompare(b.name ?? AUTO));
    // Interfaces first, then entities, then view models, each by name.
    const order: Kind[] = ['interface', 'entity', 'viewModel'];
    const types = node.types.filter(t => whole || hit(t.name))
      .sort((a, b) => order.indexOf(a.kind) - order.indexOf(b.kind) || a.name.localeCompare(b.name));
    return whole || children.length || sheets.length || types.length ? { ...node, children, sheets, types } : null;
  };
  return root.children.map(c => keep(c, false)).filter((c): c is NsNode => c != null).sort((a, b) => a.name.localeCompare(b.name));
}

function Tree({ view, all, place, setPlace, sheetsOf, own, onOpen, onNewSheet, onNewPackage, onRenameSheet, onRemoveSheet }: {
  view: ModelView; all: Box[]; place: Place; setPlace: (p: Place) => void; sheetsOf: (layer: string) => Sheets['packages']; own: string[];
  onOpen: (id: string) => void; onNewSheet: (layer: string, pkg: string) => void; onNewPackage: (layer: string, parent: string) => void;
  onRenameSheet: (layer: string, pkg: string, name: string) => void; onRemoveSheet: (layer: string, pkg: string, name: string) => void;
}) {
  const [filter, setFilter] = useState('');
  const q = filter.trim().toLowerCase();
  const hit = (text: string) => !q || text.toLowerCase().includes(q);
  const packages = view.layers.flatMap<Package>(({ name: layer, namespace }) => {
    const sheets = sheetsOf(layer);
    // An own layer always has its namespace's package, to put its first type in.
    const names = new Set([...(own.includes(layer) ? [namespace] : []), ...all.filter(b => b.layer === layer).map(b => b.namespace), ...Object.keys(sheets)]);
    return [...names].map(ns => ({ layer, ns, sheets: sheets[ns]?.sheets.map(s => s.name) ?? [] }));
  });
  const tree = namespaces(packages, all, hit);
  const below = (ns: string, parent: string) => ns.startsWith(parent + '.');
  const ownPackages = packages.filter(p => own.includes(p.layer));
  /** The own layers a new sheet or package of a namespace can go to: those that have something in it, else those that have below it. */
  const layersFor = (ns: string) => {
    const at = ownPackages.filter(p => p.ns === ns);
    return [...new Set((at.length ? at : ownPackages.filter(p => below(p.ns, ns))).map(p => p.layer))];
  };

  const node = (n: NsNode): ReactNode => {
    const layers = layersFor(n.ns);
    return (
      <NavLink key={`${n.ns}-${!!q}`} label={n.name} title={n.ns} childrenOffset="xs" leftSection={<span className="er-tree-icon">⌗</span>}
        defaultOpened={!!q || place.pkg === n.ns || below(place.pkg, n.ns) || ownPackages.some(p => below(p.ns, n.ns))}
        rightSection={layers.length ? <AddToPackage ns={n.ns} layers={layers} onSheet={layer => onNewSheet(layer, n.ns)} onPackage={layer => onNewPackage(layer, n.ns)} /> : undefined}>
        {n.children.map(node)}
        {n.types.map(t => (
          <div key={t.id} draggable onDragStart={e => { e.dataTransfer.setData(DRAG_TYPE, t.id); e.dataTransfer.effectAllowed = 'copy'; }}
            onDoubleClick={() => onOpen(t.id)} title={`${t.fullName}, declared in ${t.layer}: drag onto a sheet, double-click to open`}>
            <NavLink label={t.name} className={`er-tree-type er-tree-${t.kind}`}
              leftSection={<span className="er-tree-icon">{t.kind === 'interface' ? '◇' : t.kind === 'viewModel' ? '▢' : '▭'}</span>} />
          </div>
        ))}
        {n.sheets.map(({ layer, name }) => (
          // The layer only where several have sheets in the namespace.
          <NavLink key={`s-${layer}/${name ?? ''}`} label={name ?? AUTO} description={n.layers.length > 1 ? layer : undefined} title={`Sheet of the layer ${layer}`}
            leftSection={<span className="er-tree-icon">▤</span>} c={name ? undefined : 'dimmed'}
            active={place.layer === layer && place.pkg === n.ns && place.sheet === name}
            onClick={() => setPlace({ layer, pkg: n.ns, sheet: name })}
            rightSection={own.includes(layer) && name && (
              <Group gap={0} wrap="nowrap">
                <ActionIcon size="xs" variant="subtle" color="gray" title="Rename" onClick={e => { e.stopPropagation(); onRenameSheet(layer, n.ns, name); }}>✎</ActionIcon>
                <ActionIcon size="xs" variant="subtle" color="gray" title="Remove the sheet (what is on it stays)" onClick={e => { e.stopPropagation(); onRemoveSheet(layer, n.ns, name); }}>✕</ActionIcon>
              </Group>
            )} />
        ))}
      </NavLink>
    );
  };

  return (
    <div className="er-tree">
      <TextInput size="xs" m="xs" placeholder="Filter: namespace, sheet, entity…" value={filter} onChange={e => setFilter(e.currentTarget.value)}
        rightSection={filter && <ActionIcon size="xs" variant="subtle" color="gray" onClick={() => setFilter('')} aria-label="Clear">✕</ActionIcon>} />
      <ScrollArea className="er-tree-items">
        {tree.map(node)}
        {tree.length === 0 && <Text size="xs" c="dimmed" p="xs">Nothing matches.</Text>}
      </ScrollArea>
    </div>
  );
}

/** Adds a sheet or a package to a namespace; where several own layers could have it, asks for the layer. */
function AddToPackage({ ns, layers, onSheet, onPackage }: { ns: string; layers: string[]; onSheet: (layer: string) => void; onPackage: (layer: string) => void }) {
  const items = (what: string, onNew: (layer: string) => void) => (layers.length === 1
    ? <Menu.Item onClick={() => onNew(layers[0])}>New {what}</Menu.Item>
    : <>
      <Menu.Label>New {what} in the layer</Menu.Label>
      {[...layers].reverse().map(l => <Menu.Item key={l} onClick={() => onNew(l)}>{l}</Menu.Item>)}
    </>);
  // The clicks stay here: the namespace would open or close.
  return (
    <span onClick={e => e.stopPropagation()}>
      <Menu position="bottom-end" withinPortal>
        <Menu.Target><ActionIcon size="xs" variant="subtle" title={`New sheet or package in ${ns}`}>+</ActionIcon></Menu.Target>
        <Menu.Dropdown>
          {items('sheet', onSheet)}
          {items('package', onPackage)}
        </Menu.Dropdown>
      </Menu>
    </span>
  );
}

/** A sheet's name, any text, or a package's: a part of a namespace. */
function NameForm({ value, taken, isPackage, onDone }: { value: string; taken: string[]; isPackage?: boolean; onDone: (name: string) => void }) {
  const [name, setName] = useState(value);
  const error = name.trim() === value ? null
    : isPackage && !identifier.test(name.trim()) ? 'A letter or _, then letters, digits or _.'
    : taken.includes(name.trim()) ? (isPackage ? 'There is a package or type of that name.' : 'There is a sheet of that name.') : null;
  return (
    <form onSubmit={e => { e.preventDefault(); if (name.trim() && !error) onDone(name.trim()); }}>
      <TextInput label="Name" value={name} onChange={e => setName(e.currentTarget.value)} error={error} data-autofocus required />
      <Group justify="flex-end" mt="md"><Button type="submit">OK</Button></Group>
    </form>
  );
}

/** A comment's text; onRemove: only for one that is there already. */
function CommentForm({ value, onDone, onRemove }: { value: string; onDone: (text: string) => void; onRemove?: () => void }) {
  const [text, setText] = useState(value);
  return (
    <form onSubmit={e => { e.preventDefault(); if (text.trim()) onDone(text.trim()); }}>
      <Textarea label="Text" value={text} onChange={e => setText(e.currentTarget.value)} autosize minRows={4} maxRows={16} data-autofocus required />
      <Group justify="space-between" mt="md">
        {onRemove ? <Button variant="subtle" color="red" onClick={onRemove}>Delete</Button> : <span />}
        <Button type="submit" disabled={!text.trim()}>OK</Button>
      </Group>
    </form>
  );
}
