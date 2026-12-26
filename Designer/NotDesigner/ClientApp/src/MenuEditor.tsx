// An entity's menus (System.Object's main is the navigation): groups, commands and references to other menus.
import { useState, type ReactNode } from 'react';
import { ActionIcon, Badge, Button, Checkbox, Group, NavLink, Paper, Stack, Text, TextInput, Title, Tooltip } from '@mantine/core';
import type { UiEntity, Yaml, YamlObject } from './api';
import { TextsField, ValueField, type FieldProps } from './uiFields';
import { get, isObject, set, textOf } from './uiState';

type Kind = 'group' | 'command' | 'reference';
const KINDS: Kind[] = ['group', 'command', 'reference'];

/** A menu item as the file writes it: { group: { name, ... } }, { command: { ... } } or { reference: { ... } }. */
type Item = YamlObject;
const kindOf = (item: Item): Kind => KINDS.find(k => k in item) ?? 'command';
const bodyOf = (item: Item) => (isObject(item[kindOf(item)]) ? item[kindOf(item)] : {}) as YamlObject;
const nameOf = (item: Item) => String(bodyOf(item).name ?? '');
const itemsOf = (value: Yaml | undefined): Item[] => (Array.isArray(value) ? value.filter(isObject) : []);

/** An item of the menu as it shows: the merged one, with what is below and what the file sets. path: the names from the menu down. */
interface Node { kind: Kind; name: string; path: string[]; below: YamlObject | null; own: YamlObject | null; body: YamlObject; children: Node[] }

/**
 * The menu as the merger makes it: items matched by name; a group or command takes what the file sets field by field,
 * a reference is replaced; new items come after the others. The order then follows priority (highest first).
 */
function merge(below: Item[], own: Item[], path: string[]): Node[] {
  const nodes: Node[] = below.map(b => node(b, own.find(o => nameOf(o) === nameOf(b)) ?? null, path));
  for (const o of own)
    if (!below.some(b => nameOf(b) === nameOf(o))) nodes.push(node(null, o, path));
  return nodes.map((n, i) => ({ n, i })).sort((a, b) => (Number(b.n.body.priority ?? 0) - Number(a.n.body.priority ?? 0)) || a.i - b.i).map(x => x.n);
}

function node(below: Item | null, own: Item | null, path: string[]): Node {
  const kind = kindOf((below ?? own)!);
  const b = below ? bodyOf(below) : null, o = own ? bodyOf(own) : null;
  const name = nameOf((below ?? own)!);
  const body: YamlObject = kind === 'reference' ? { ...(o ?? b ?? {}) } : { ...(b ?? {}), ...(o ?? {}) };
  if (kind !== 'reference' && b && o && isObject(b.style) && isObject(o.style)) body.style = { ...b.style, ...o.style };
  return {
    kind, name, path: [...path, name], below: b, own: o, body,
    children: kind === 'group' ? merge(itemsOf(b?.items), itemsOf(o?.items), [...path, name]) : [],
  };
}

/** The file's item at a path (the groups on the way made if missing), or null if it has none and make is false. */
function ownItem(menu: YamlObject, path: string[], kind: Kind | null, make: boolean): YamlObject | null {
  let items = (Array.isArray(menu.items) ? menu.items : make ? (menu.items = []) : []) as Item[];
  let body: YamlObject | null = null;
  path.forEach((name, i) => {
    const last = i === path.length - 1;
    let item = items.find(x => nameOf(x) === name);
    if (!item) {
      if (!make) { body = null; items = []; return; }
      item = { [last ? kind! : 'group']: { name } };
      items.push(item);
    }
    body = bodyOf(item);
    if (!last) items = (Array.isArray(body.items) ? body.items : make ? (body.items = []) : []) as Item[];
  });
  return body;
}

/** Takes out the file's items that set nothing beyond their name for an item that is below (they only made the way to one). */
function prune(items: Item[], below: Item[]): Item[] {
  return items.filter(item => {
    const body = bodyOf(item);
    const under = below.find(b => nameOf(b) === nameOf(item));
    if (isObject(body.items) || Array.isArray(body.items)) body.items = prune(itemsOf(body.items), itemsOf(under ? bodyOf(under).items : undefined));
    if (Array.isArray(body.items) && body.items.length === 0) delete body.items;
    return !under || Object.keys(body).some(k => k !== 'name');
  });
}

/** The merged menu as the file would write it whole (for a menu that no longer merges with the one below). */
function toFile(nodes: Node[]): Item[] {
  return nodes.map(n => {
    const body: YamlObject = { ...n.body };
    if (n.kind === 'group') body.items = toFile(n.children);
    return { [n.kind]: body };
  });
}

export function MenuEditor({ entity, entities, languages, origin, own, below, onChange }: Omit<FieldProps, 'path'> & {
  entity: UiEntity; entities: UiEntity[]; languages: string[]; origin: (unit: string) => ReactNode;
}) {
  const names = [...new Set([...Object.keys((get(below, ['menus']) as YamlObject) ?? {}), ...Object.keys((get(own ?? undefined, ['menus']) as YamlObject) ?? {})])].sort();
  const [menu, setMenu] = useState<string | null>(names.includes('main') ? 'main' : names[0] ?? null);
  const [chosen, setChosen] = useState<string[] | null>(null);
  const [name, setName] = useState('');
  const language = languages.find(l => l) ?? '';
  const belowMenu = (menu ? get(below, ['menus', menu]) : undefined) as YamlObject | undefined;
  const ownMenu = (menu ? get(own ?? undefined, ['menus', menu]) : undefined) as YamlObject | undefined;
  const replaces = ownMenu?.merge === false;
  const nodes = merge(replaces ? [] : itemsOf(belowMenu?.items), itemsOf(ownMenu?.items), []);
  const all: Node[] = [];
  const walk = (ns: Node[]) => ns.forEach(n => { all.push(n); walk(n.children); });
  walk(nodes);
  const selected = chosen ? all.find(n => JSON.stringify(n.path) === JSON.stringify(chosen)) : undefined;

  /** Changes the file's menu: a step on it, then what only made the way to an item below goes again. */
  const edit = (step: (m: YamlObject) => void) => onChange(o => {
    const m = (get(o, ['menus', menu!]) as YamlObject | undefined) ?? {};
    step(m);
    m.items = prune(itemsOf(m.items), replaces || m.merge === false ? [] : itemsOf(belowMenu?.items));
    if (Array.isArray(m.items) && m.items.length === 0) delete m.items;
    set(o, ['menus', menu!], Object.keys(m).length ? m : undefined);
  });

  const add = (kind: Kind) => {
    const parent = selected?.kind === 'group' ? selected : null;
    const siblings = parent ? parent.children : nodes;
    let n = `new${kind[0].toUpperCase()}${kind.slice(1)}`;
    for (let i = 2; siblings.some(s => s.name === n); i++) n = `new${kind[0].toUpperCase()}${kind.slice(1)}${i}`;
    const body: YamlObject = kind === 'reference' ? { name: n, menu: 'main' } : kind === 'command' ? { name: n, workflowType: 'View' } : { name: n, items: [] };
    edit(m => {
      if (parent) {
        const g = ownItem(m, parent.path, 'group', true)!;
        (g.items as Item[]).push({ [kind]: body });
      } else (m.items as Item[] | undefined ?? (m.items = [])).push({ [kind]: body });
    });
    setChosen([...(parent?.path ?? []), n]);
  };

  const remove = (n: Node) => {
    edit(m => {
      const parentItems = n.path.length === 1 ? itemsOf(m.items) : itemsOf(ownItem(m, n.path.slice(0, -1), 'group', false)?.items);
      const index = parentItems.findIndex(x => nameOf(x) === n.name);
      if (index < 0) return;
      if (n.path.length === 1) (m.items as Item[]).splice(index, 1);
      else (ownItem(m, n.path.slice(0, -1), 'group', false)!.items as Item[]).splice(index, 1);
    });
    setChosen(null);
  };

  const row = (n: Node, depth: number): ReactNode => {
    const title = textOf(n.body.title, language) ?? textOf(n.body.title, '') ?? n.name;
    return (
      <div key={n.path.join('/')}>
        <div className={`mn-row${chosen && JSON.stringify(chosen) === JSON.stringify(n.path) ? ' mn-chosen' : ''}`} style={{ paddingLeft: 8 + depth * 18 }}
          onClick={() => setChosen(n.path)}>
          <Badge size="xs" variant="light" color={n.kind === 'group' ? 'grape' : n.kind === 'reference' ? 'teal' : 'blue'}>{n.kind}</Badge>
          <Text size="sm" fw={n.kind === 'group' ? 600 : 400}>{title}</Text>
          <Text size="xs" c="dimmed" ff="monospace">{n.name}</Text>
          {n.body.icon != null && <Text size="xs" c="dimmed">icon {String(n.body.icon)}</Text>}
          {n.body.priority != null && <Badge size="xs" variant="outline" color="gray">priority {String(n.body.priority)}</Badge>}
          {n.kind === 'reference' && <Text size="xs" c="dimmed">→ {String(n.body.menu ?? '')}{n.body.entity ? ` of ${String(n.body.entity)}` : ''}</Text>}
          {n.own && <Tooltip label={n.below ? 'Changed here' : 'Added here'}><span className={n.below ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} /></Tooltip>}
        </div>
        {n.children.map(c => row(c, depth + 1))}
      </div>
    );
  };

  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list">
        {names.map(n => (
          <NavLink key={n} label={n} active={n === menu} onClick={() => { setMenu(n); setChosen(null); }}
            rightSection={get(own ?? undefined, ['menus', n]) !== undefined && <span className={entity.origins[`menus/${n}`] ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />} />
        ))}
        {names.length === 0 && <Text size="xs" c="dimmed" p="xs">None yet.</Text>}
        <Group gap={4} mt="xs" wrap="nowrap">
          <TextInput size="xs" placeholder="New menu" value={name} onChange={ev => setName(ev.currentTarget.value)} style={{ flex: 1 }} />
          <ActionIcon size="md" variant="light" disabled={!/^[A-Za-z_][A-Za-z0-9_]*$/.test(name) || names.includes(name)} title="Add the menu"
            onClick={() => { onChange(o => set(o, ['menus', name], { items: [] })); setMenu(name); setName(''); }}>+</ActionIcon>
        </Group>
      </Stack>
      {menu && (
        <div className="mn">
          <Stack gap="xs" style={{ minWidth: 0 }}>
            <Group justify="space-between">
              <Group gap={6}><Title order={5}>{menu}</Title>{origin(`menus/${menu}`)}</Group>
              <Group gap="xs">
                <Button size="compact-xs" variant="light" onClick={() => add('group')}>+ Group</Button>
                <Button size="compact-xs" variant="light" onClick={() => add('command')}>+ Command</Button>
                <Button size="compact-xs" variant="light" onClick={() => add('reference')}>+ Reference</Button>
              </Group>
            </Group>
            {belowMenu && (
              <Checkbox size="xs" checked={replaces}
                label="Replace the menu below (else this layer's items join it: the same names change those, new ones come after them)"
                onChange={e => {
                  const on = e.currentTarget.checked;
                  edit(m => {
                    if (on) { m.items = toFile(nodes); m.merge = false; }
                    else delete m.merge;
                  });
                }} />
            )}
            <Text size="xs" c="dimmed">New items go into the chosen group. The order follows priority (highest first), then where they come from.</Text>
            <Paper withBorder className="mn-tree">
              {nodes.length === 0 ? <Text size="xs" c="dimmed" p="xs">No items yet.</Text> : nodes.map(n => row(n, 0))}
            </Paper>
          </Stack>
          {selected && (
            <ItemSettings key={selected.path.join('/')} node={selected} entities={entities} languages={languages} replaces={replaces}
              onChange={step => edit(m => step(ownItem(m, selected.path, selected.kind, true)!))}
              onRename={n => { edit(m => { ownItem(m, selected.path, selected.kind, true)!.name = n; }); setChosen([...selected.path.slice(0, -1), n]); }}
              onReset={() => edit(m => {
                const body = ownItem(m, selected.path, selected.kind, false);
                if (body) for (const k of Object.keys(body)) if (k !== 'name' && k !== 'items') delete body[k];
              })}
              onRemove={() => remove(selected)} />
          )}
        </div>
      )}
    </div>
  );
}

function ItemSettings({ node, entities, languages, replaces, onChange, onRename, onReset, onRemove }: {
  node: Node; entities: UiEntity[]; languages: string[]; replaces: boolean;
  onChange: (step: (body: YamlObject) => void) => void; onRename: (name: string) => void; onReset: () => void; onRemove: () => void;
}) {
  const field = { own: node.own, below: node.below ?? {}, onChange };
  const [name, setName] = useState(node.name);
  const fromBelow = !!node.below && !replaces;
  const full = entities.map(e => e.fullName);
  return (
    <Paper withBorder p="sm">
      <Stack gap={6}>
        <Group justify="space-between">
          <Title order={6} tt="capitalize">{node.kind}</Title>
          <Group gap={4}>
            {fromBelow && node.own && <Button size="compact-xs" variant="subtle" onClick={onReset}>Reset to below</Button>}
            {!fromBelow && <Button size="compact-xs" color="red" variant="light" onClick={onRemove}>Remove</Button>}
          </Group>
        </Group>
        {fromBelow
          ? <Text size="xs" c="dimmed">From below: what is set here changes it; it can be removed only where the menu replaces the one below.</Text>
          : <TextInput size="xs" label="Name" value={name} onChange={e => setName(e.currentTarget.value)}
              onBlur={() => { if (name !== node.name && /^[A-Za-z_][A-Za-z0-9_]*$/.test(name)) onRename(name); }} />}
        {node.kind !== 'reference' && <>
          <TextsField label="Title" languages={languages} path={['title']} {...field} />
          <Group grow align="flex-start">
            <ValueField label="Icon" kind="text" path={['icon']} {...field} />
            <ValueField label="Priority" kind="number" path={['priority']} {...field} />
          </Group>
          <ValueField label="Shown if (expression)" kind="text" path={['filter']} {...field} />
        </>}
        {node.kind === 'command' && <>
          <Group grow align="flex-start">
            <ValueField label="Workflow" kind="select" data={['View', 'Add', 'Custom']} path={['workflowType']} {...field} />
            <ValueField label="Shortcut" kind="text" path={['shortcut']} {...field} />
          </Group>
          <ValueField label="Entity" kind="select" data={full} path={['workflowEntity']} {...field} />
          <ValueField label="Workflow name (Custom)" kind="text" path={['workflowName']} {...field} />
          <Group grow align="flex-start">
            <ValueField label="List" kind="text" path={['style', 'list']} {...field} />
            <ValueField label="Form" kind="text" path={['style', 'form-name']} {...field} />
            <ValueField label="Lookup" kind="text" path={['style', 'lookup']} {...field} />
          </Group>
        </>}
        {node.kind === 'reference' && <>
          <ValueField label="Menu" kind="text" path={['menu']} {...field} />
          <ValueField label="Of the entity" kind="select" data={full} path={['entity']} {...field} />
        </>}
      </Stack>
    </Paper>
  );
}
