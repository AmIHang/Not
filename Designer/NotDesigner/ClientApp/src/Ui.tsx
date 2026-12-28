import { useMemo, useState, type ReactNode } from 'react';
import {
  ActionIcon, Alert, Anchor, Autocomplete, Badge, Button, Checkbox, ColorSwatch, Group, Modal, MultiSelect, NavLink, NumberInput, ScrollArea, Select, Stack,
  TagsInput, Tabs, Text, TextInput, Title, Tooltip,
} from '@mantine/core';
import { AddChoice, AddNamed } from './AddButton';
import { MenuEditor } from './MenuEditor';
import { languageTitle, Origin, OtherStyles, TextsField, ValueField, type FieldProps } from './uiFields';
import { FormBuilder } from './FormBuilder';
import { ui as uiApi, type UiAccent, type UiEntity, type UiKind, type UiMember, type UiView, type Yaml, type YamlObject } from './api';
import { RulesEditor } from './RulesEditor';
import { WorkflowsEditor } from './WorkflowsEditor';
import { EventsEditor } from './EventsEditor';
import { ColorButton, toHex } from '../../../../Client/src/controls/ColorField';
import { OutdatedNotice, useFollowedView, useLeave, useOutdated, useUnsaved } from './files';
import {
  ACCENTS, column, columnOf, CONTROLS, cssColor, DEFAULT_ACCENT, diffLines, unitValue, effective, get, isObject, overridesOf, resultOf, set, textOf, toYaml, withText,
} from './uiState';

/** What the layer's UI file sets, by entity (null: nothing). */
type Drafts = Record<string, YamlObject | null>;

/** What the file sets for the whole application (its accent), among the drafts like an entity; no entity has this name. */
const LAYER = '(layer)';

const ownOf = (view: UiView): Drafts => ({
  ...Object.fromEntries(view.entities.map(e => [e.fullName, e.own ? structuredClone(e.own) : null])),
  ...(view.accent ? { [LAYER]: view.accent.own === null ? null : { accent: structuredClone(view.accent.own) } } : {}),
});

/**
 * The entities of one of a layer's files (the UI, or its workflows, rules or events): a tree on the right, the
 * chosen entity in the middle. chosen and setChosen from outside keep one entity chosen
 * across several of them, layer and setLayer the layer (null: the project's top one).
 */
export function UiDesigner({ path, kind = 'ui', chosen: outerChosen, setChosen: outerSetChosen, layer: outerLayer, setLayer: outerSetLayer }: {
  path: string; kind?: UiKind; chosen?: string | null; setChosen?: (fullName: string) => void; layer?: string | null; setLayer?: (layer: string) => void;
}) {
  const [ownLayer, setOwnLayer] = useState<string | null>(null);
  const layer = outerSetLayer ? outerLayer ?? null : ownLayer;
  const { view, latest, saved: setView, problem } = useFollowedView(() => uiApi.load(path, kind, layer), [path, kind, layer]);
  // The chosen entity stays chosen when a save loads the UI again.
  const [ownChosen, setOwnChosen] = useState<string | null>(null);
  const chosen = outerSetChosen ? outerChosen ?? null : ownChosen;
  const setChosen = outerSetChosen ?? setOwnChosen;
  if (problem && !view) return <Alert color="red">{problem}</Alert>;
  if (!view) return <Text c="dimmed">Loading…</Text>;
  return <Editor key={`${view.layer}/${view.version}`} path={path} view={view} latest={latest} onSaved={setView} setLayer={outerSetLayer ?? setOwnLayer}
    chosen={chosen ?? view.entities.find(e => e.layer === view.layer)?.fullName ?? null} setChosen={setChosen} />;
}

function Editor({ path, view, latest, onSaved, setLayer, chosen, setChosen }: {
  path: string; view: UiView; latest: UiView | null; onSaved: (v: UiView) => void; setLayer: (layer: string) => void; chosen: string | null; setChosen: (fullName: string) => void;
}) {
  const saved = useMemo(() => ownOf(view), [view]);
  const [history, setHistory] = useState({ list: [saved], at: 0 });
  const current = history.list[history.at];
  const changed = Object.keys(current).filter(k => JSON.stringify(current[k]) !== JSON.stringify(saved[k]));
  const [problem, setProblem] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [diff, setDiff] = useState<string | null>(null);
  const outdated = useOutdated(view, latest, changed.length > 0, saving, onSaved);
  const entity = view.entities.find(e => e.fullName === chosen);

  useUnsaved(changed.length > 0);
  const leave = useLeave();

  /** Changes what the file sets for an entity: a step undo goes back to. */
  const change = (fullName: string, step: (own: YamlObject) => void) => {
    const next = structuredClone(current);
    const own = next[fullName] ?? {};
    step(own);
    next[fullName] = Object.keys(own).length ? own : null;
    setHistory({ list: [...history.list.slice(0, history.at + 1), next], at: history.at + 1 });
  };

  const save = async () => {
    setSaving(true); setProblem(null);
    try {
      const entities = Object.fromEntries(changed.filter(k => k !== LAYER).map(k => [k, current[k]]));
      const accent = changed.includes(LAYER) ? { value: current[LAYER]?.accent ?? null } : undefined;
      const result = await uiApi.save(path, view.version, view.layer, entities, view.kind, accent);
      onSaved(result.ui);
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="ui-designer">
      <div className="er-main">
        <Group className="er-toolbar" gap="xs" px="xs" py={6} justify="space-between" wrap="nowrap">
          <Group gap="xs" wrap="nowrap">
            {view.layers.length > 1
              ? <Select size="xs" aria-label="Layer" allowDeselect={false} data={[...view.layers].reverse()} value={view.layer}
                  onChange={l => l && l !== view.layer && leave(() => setLayer(l))} />
              : <Text size="sm" c="dimmed">Layer {view.layer}:</Text>}
            <Text size="sm" c="dimmed">{view.file ?? 'no file yet (made on saving)'}</Text>
          </Group>
          {view.app && (
            <Tooltip multiline w={320} label="The app, running while developing (dotnet run in its web project), reads its UI again whenever you save here: reload its page to see the change.">
              <Anchor size="sm" href={view.app} target="_blank" rel="noreferrer">Open the app ↗</Anchor>
            </Tooltip>
          )}
          <Group gap="xs" wrap="nowrap">
            <Button size="xs" variant="subtle" disabled={history.at === 0} onClick={() => setHistory({ ...history, at: history.at - 1 })}>Undo</Button>
            <Button size="xs" variant="subtle" disabled={history.at === history.list.length - 1} onClick={() => setHistory({ ...history, at: history.at + 1 })}>Redo</Button>
            <Button size="xs" disabled={!changed.length} loading={saving} onClick={() => void save()}>{changed.length ? 'Save' : 'Saved'}</Button>
          </Group>
        </Group>
        {outdated && latest && <OutdatedNotice onTake={() => onSaved(latest)} />}
        {problem && <Alert color="red" withCloseButton onClose={() => setProblem(null)} m="xs">{problem}</Alert>}
        <ScrollArea className="ui-content">
          {chosen === LAYER && view.accent
            ? <LayerEditor layer={view.layer} accent={view.accent} own={current[LAYER]} onChange={step => change(LAYER, step)} />
            : entity
            ? view.kind === 'ui'
              ? <EntityEditor key={entity.fullName} entity={entity} own={current[entity.fullName]} languages={view.languages}
                  entities={view.entities} onChange={step => change(entity.fullName, step)} onDiff={setDiff} />
              : <LogicEntity key={entity.fullName} kind={view.kind} entity={entity} own={current[entity.fullName]} languages={view.languages}
                  path={path} entities={view.entities} saved={!changed.includes(entity.fullName)}
                  onChange={step => change(entity.fullName, step)} onDiff={setDiff} />
            : <Text c="dimmed" size="sm" p="md">Choose an entity on the right.</Text>}
        </ScrollArea>
      </div>
      <EntityTree view={view} own={current} chosen={chosen} onChoose={setChosen} />
      <Modal opened={!!diff && !!entity} onClose={() => setDiff(null)} size="xl"
        title={entity && diff ? `${entity.fullName.split('.').pop()}: ${diff.replace('/', ' ')}` : ''}>
        {entity && diff && <DiffView entity={entity} unit={diff} own={current[entity.fullName]} layer={view.layer} />}
      </Modal>
    </div>
  );
}

// ── The tree ──────────────────────────────────────────────────────────────────

interface NsNode { name: string; ns: string; entities: UiEntity[]; children: NsNode[] }

function EntityTree({ view, own, chosen, onChoose }: { view: UiView; own: Drafts; chosen: string | null; onChoose: (fullName: string) => void }) {
  const [filter, setFilter] = useState('');
  const q = filter.trim().toLowerCase();
  const nsOf = (full: string) => full.slice(0, full.lastIndexOf('.'));
  const nameOf = (full: string) => full.slice(full.lastIndexOf('.') + 1);
  const tree = (entities: UiEntity[]) => {
    const root: NsNode = { name: '', ns: '', entities: [], children: [] };
    for (const e of entities.filter(e => !q || e.fullName.toLowerCase().includes(q))) {
      let node = root;
      nsOf(e.fullName).split('.').forEach((part, i, parts) => {
        const ns = parts.slice(0, i + 1).join('.');
        let child = node.children.find(c => c.ns === ns);
        if (!child) node.children.push(child = { name: part, ns, entities: [], children: [] });
        node = child;
      });
      node.entities.push(e);
    }
    return root.children;
  };
  const render = (n: NsNode): ReactNode => (
    <NavLink key={`${n.ns}-${!!q}`} label={n.name} title={n.ns} childrenOffset="xs" leftSection={<span className="er-tree-icon">⌗</span>}
      defaultOpened={!!q || (chosen ?? '').startsWith(n.ns + '.')}>
      {n.children.sort((a, b) => a.name.localeCompare(b.name)).map(render)}
      {n.entities.sort((a, b) => a.fullName.localeCompare(b.fullName)).map(e => (
        <NavLink key={e.fullName} label={nameOf(e.fullName)} active={chosen === e.fullName} onClick={() => onChoose(e.fullName)}
          leftSection={<span className="er-tree-icon">{e.viewModel ? '▢' : '▭'}</span>} title={e.layer ? `${e.fullName}, declared in ${e.layer}` : `${e.fullName}, a platform type`}
          rightSection={<SetDot entity={e} own={own[e.fullName]} />} />
      ))}
    </NavLink>
  );

  // No layers here: every entity's UI is set in this layer's file, for one of a lower layer as an override.
  // View models have no workflows and events.
  const nodes = tree(view.entities.filter(e => !e.viewModel || view.kind === 'ui' || view.kind === 'rules'));
  return (
    <div className="er-tree">
      <TextInput size="xs" m="xs" placeholder="Filter: namespace, entity…" value={filter} onChange={e => setFilter(e.currentTarget.value)}
        rightSection={filter && <ActionIcon size="xs" variant="subtle" color="gray" onClick={() => setFilter('')} aria-label="Clear">✕</ActionIcon>} />
      <ScrollArea className="er-tree-items">
        {view.accent && !q && (
          <NavLink label="Application" description={`accent colour, set in ${view.layer}`} active={chosen === LAYER} onClick={() => onChoose(LAYER)}
            leftSection={<span className="er-tree-icon">◐</span>} rightSection={own[LAYER] && (
              <Tooltip label={view.accent.origin ? `Overrides ${view.accent.origin}` : 'Set in this layer'}>
                <span className={view.accent.origin ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />
              </Tooltip>
            )} />
        )}
        {nodes.sort((a, b) => a.name.localeCompare(b.name)).map(render)}
        {nodes.length === 0 && <Text size="xs" c="dimmed" p="xs">Nothing matches.</Text>}
      </ScrollArea>
    </div>
  );
}

/** Whether this layer's file sets something for an entity: orange where that overrides a lower layer. */
function SetDot({ entity, own }: { entity: UiEntity; own: YamlObject | null }) {
  if (!own) return null;
  const overridden = overridesOf(entity, own);
  return (
    <Tooltip label={overridden.length ? `Overrides ${[...new Set(overridden.map(u => entity.origins[u]))].join(', ')}: ${overridden.join(', ')}` : 'Set in this layer'}>
      <span className={overridden.length ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />
    </Tooltip>
  );
}

// ── The application ───────────────────────────────────────────────────────────

/** What the layer sets for the whole application: its accent colour, for every theme and for single ones. */
function LayerEditor({ layer, accent, own, onChange }: {
  layer: string; accent: UiAccent; own: YamlObject | null; onChange: (step: (own: YamlObject) => void) => void;
}) {
  const mine = own?.accent;
  const every = textOf(mine, '');
  // A colour for every theme starts anew: the lower layers' colours of single themes do not count then (as the merger has it).
  const below = (theme: string) => (theme !== '' && every !== undefined ? undefined : textOf(accent.below, theme));
  const themes = [...new Set(['', 'dark', ...[mine, accent.below].flatMap(v => (isObject(v) ? Object.keys(v) : []))])];
  const put = (theme: string, color: string) => {
    if (color !== (textOf(mine, theme) ?? '')) onChange(o => set(o, ['accent'], withText(o.accent, theme, color)));
  };
  return (
    <Stack p="md" gap="sm">
      <div>
        <Title order={4}>Application</Title>
        <Text size="xs" c="dimmed">What the layer {layer} sets for the whole application; a higher layer may set its own.</Text>
        {own && accent.origin && <Text size="xs" c="orange.8">Overrides {accent.origin}: accent</Text>}
      </div>
      <Title order={5}>Accent colour</Title>
      {themes.map(theme => {
        const value = textOf(mine, theme);
        const fallback = below(theme) ?? (theme === '' ? undefined : every ?? textOf(accent.below, '')) ?? DEFAULT_ACCENT;
        return (
          <Group key={theme} gap={6} wrap="nowrap" align="flex-end" maw={360}>
          <Autocomplete key={value ?? ''} size="xs" flex={1} data={ACCENTS} placeholder={fallback} defaultValue={value ?? ''}
            label={<Group gap={6} wrap="nowrap">
              <span>{theme === '' ? 'Every theme' : `${theme[0].toUpperCase()}${theme.slice(1)} theme`}</span>
              <Origin here={value !== undefined} below={below(theme)} />
            </Group>}
            description={theme === '' ? undefined : 'Empty: the colour for every theme'}
            leftSection={<Swatch color={value ?? fallback} />} renderOption={({ option }) => <Group gap="xs"><Swatch color={option.value} />{option.value}</Group>}
            onOptionSubmit={v => put(theme, v)} onBlur={e => { const v = e.currentTarget.value.trim(); put(theme, (v.startsWith('#') ? toHex(v) : undefined) ?? v); }} />
          <ColorButton size={30} label="Pick a colour" color={cssColor(value ?? fallback)} onChange={hex => put(theme, hex)} />
          </Group>
        );
      })}
      <Text size="xs" c="dimmed">A hex colour, one of the palette, or one the application's client adds to its theme.</Text>
    </Stack>
  );
}

const Swatch = ({ color }: { color: string }) => <ColorSwatch size={14} color={cssColor(color)} />;

// ── An entity ─────────────────────────────────────────────────────────────────

function EntityEditor({ entity, own, languages, entities, onChange, onDiff }: {
  entity: UiEntity; own: YamlObject | null; languages: string[]; entities: UiEntity[]; onChange: (step: (own: YamlObject) => void) => void;
  onDiff: (unit: string) => void;
}) {
  const field = { own, below: entity.below, onChange };
  // Custom features the file adds are features at once: in forms, lists and lookups.
  const added = Object.entries((get(own ?? undefined, ['customFeatures']) as YamlObject) ?? {})
    .filter(([name]) => !entity.members.some(m => m.name === name))
    .map(([name, f]): UiMember => ({ name, kind: 'custom', type: typeof get(f, ['data-type']) === 'string' ? String(get(f, ['data-type'])) : null }));
  const shown = added.length ? { ...entity, members: [...entity.members, ...added] } : entity;
  const declared = shown.members.filter(m => m.kind !== 'custom');
  const origin = (unit: string) => <UnitOrigin unit={unit} entity={entity} own={own} onDiff={onDiff} />;
  const properties = shown.members.filter(m => m.kind === 'property' || m.kind === 'custom').map(m => m.name);
  return (
    <Stack p="md" gap="sm">
      <Group justify="space-between">
        <div>
          <Title order={4}>{entity.fullName.split('.').pop()}</Title>
          <Text size="xs" c="dimmed">{entity.fullName}</Text>
        </div>
        {own && <Button size="xs" variant="subtle" color="red" onClick={() => onChange(o => { for (const k of Object.keys(o)) delete o[k]; })}>Remove all set here</Button>}
      </Group>
      <Tabs defaultValue="general" keepMounted={false}>
        <Tabs.List>
          <Tabs.Tab value="general">General</Tabs.Tab>
          {declared.length > 0 && <Tabs.Tab value="features">Features ({declared.length})</Tabs.Tab>}
          {entity.layer && <Tabs.Tab value="custom">Custom features ({shown.members.length - declared.length})</Tabs.Tab>}
          {entity.layer && !entity.viewModel && <Tabs.Tab value="lists">Lists</Tabs.Tab>}
          {entity.layer && <Tabs.Tab value="forms">Forms</Tabs.Tab>}
          {entity.layer && !entity.viewModel && <Tabs.Tab value="lookups">Lookups</Tabs.Tab>}
          {!entity.viewModel && <Tabs.Tab value="menus">Menus</Tabs.Tab>}
        </Tabs.List>
        <Tabs.Panel value="general" pt="sm">
          <Stack gap="sm">
            {overridesOf(entity, own).includes('style') && <Group gap={6}><Text size="xs" c="dimmed">Style</Text>{origin('style')}</Group>}
            <TextsField label="Title" languages={languages} path={['style', 'title']} {...field} />
            <TextsField label="Description" languages={languages} path={['style', 'description']} {...field} />
            <Group grow align="flex-end">
              <ValueField label="Text (what an object is shown as)" kind="select" data={properties} path={['style', 'text']} {...field} />
              <ValueField label="Accent" kind="select" data={ACCENTS} path={['style', 'accent']} {...field} />
              <ValueField label="Control (for features of this type)" kind="suggest" data={CONTROLS} path={['style', 'control-source']} {...field} />
            </Group>
            <EntityTexts languages={languages} origin={origin('texts')} {...field} />
            <OtherStyles path={['style']} known={['title', 'description', 'text', 'accent', 'control-source']} {...field} />
          </Stack>
        </Tabs.Panel>
        <Tabs.Panel value="features" pt="sm"><Features entity={{ ...shown, members: declared }} languages={languages} origin={origin} {...field} /></Tabs.Panel>
        <Tabs.Panel value="custom" pt="sm"><CustomFeatures entity={shown} languages={languages} origin={origin} {...field} /></Tabs.Panel>
        <Tabs.Panel value="lists" pt="sm"><Lists entity={shown} languages={languages} origin={origin} {...field} /></Tabs.Panel>
        <Tabs.Panel value="forms" pt="sm"><Forms entity={shown} languages={languages} origin={origin} {...field} /></Tabs.Panel>
        <Tabs.Panel value="lookups" pt="sm"><Lookups entity={shown} origin={origin} {...field} /></Tabs.Panel>
        <Tabs.Panel value="menus" pt="sm"><MenuEditor entity={shown} entities={entities} languages={languages} origin={origin} {...field} /></Tabs.Panel>
      </Tabs>
    </Stack>
  );
}

/** The entity's texts (Plural, messages, ...): one field per text. */
function EntityTexts({ languages, origin, own, below, onChange }: Omit<FieldProps, 'path'> & { languages: string[]; origin: ReactNode }) {
  const names = [...new Set([...Object.keys((get(below, ['texts']) as YamlObject) ?? {}), ...Object.keys((get(own ?? undefined, ['texts']) as YamlObject) ?? {})])].sort();
  return (
    <div>
      <Group justify="space-between" mb={4}>
        <Group gap={6}><Text size="sm" fw={500}>Texts</Text>{origin}</Group>
        <AddNamed label="Add text" placeholder="Name, e.g. Plural" taken={names} onAdd={name => onChange(o => set(o, ['texts', name], { '': name }))} />
      </Group>
      <Stack gap="xs">
        {names.map(n => <TextsField key={n} label={n} languages={languages} own={own} below={below} path={['texts', n]} onChange={onChange} />)}
      </Stack>
    </div>
  );
}

// ── Features ──────────────────────────────────────────────────────────────────

const KIND_COLOR: Record<UiMember['kind'], string> = { property: 'blue', reference: 'teal', collection: 'grape', custom: 'orange' };

function Features({ entity, languages, origin, own, below, onChange }: Omit<FieldProps, 'path'> & { entity: UiEntity; languages: string[]; origin: (unit: string) => ReactNode }) {
  const [chosen, setChosen] = useState(entity.members[0]?.name ?? null);
  const member = entity.members.find(m => m.name === chosen);
  const field = { own, below, onChange };
  const at = (...rest: string[]) => ['features', chosen!, ...rest];
  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list">
        {entity.members.map(m => (
          <NavLink key={m.name} label={m.name} active={m.name === chosen} onClick={() => setChosen(m.name)}
            description={m.type ? `${m.kind}: ${m.type.split('.').pop()}` : m.kind}
            leftSection={<Badge size="xs" variant="dot" color={KIND_COLOR[m.kind]}>{''}</Badge>}
            rightSection={get(own ?? undefined, ['features', m.name]) !== undefined && <span className={entity.origins[`features/${m.name}`] ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />} />
        ))}
      </Stack>
      {member && (
        <Stack key={member.name} gap="sm" style={{ flex: 1 }}>
          <Group justify="space-between">
            <Group gap={6}><Title order={5}>{member.name}</Title>{origin(`features/${member.name}`)}</Group>
            {get(own ?? undefined, ['features', member.name]) !== undefined &&
              <Button size="xs" variant="subtle" color="red" onClick={() => onChange(o => set(o, ['features', member.name], undefined))}>Remove all set here</Button>}
          </Group>
          <TextsField label="Title" languages={languages} path={at('style', 'title')} {...field} />
          <TextsField label="Description" languages={languages} path={at('style', 'description')} {...field} />
          <Group grow align="flex-end">
            <ValueField label="Width" kind="number" path={at('style', 'width')} {...field} />
            <ValueField label="Control" kind="suggest" data={CONTROLS} path={at('style', 'control-source')} {...field} />
            <ValueField label="Format" kind="text" path={at('style', 'format')} {...field} />
          </Group>
          <Group grow align="flex-end">
            <ValueField label="Mandatory in forms" kind="bool" path={at('style', 'mandatory')} {...field} />
            <ValueField label="Edit" kind="select" data={['none', 'add']} path={at('edit')} {...field} />
            <ValueField label="Initial value (JSON)" kind="text" path={at('style', 'initial-value')} {...field} />
          </Group>
          <ValueField label="Edit condition (expression)" kind="text" path={at('edit-condition')} {...field} />
          {member.kind !== 'property' && member.kind !== 'custom' && (
            <ValueField label="List shown to choose (reference)" kind="text" path={at('style', 'list')} {...field} />
          )}
          <OtherStyles path={at('style')} known={['title', 'description', 'width', 'control-source', 'format', 'mandatory', 'initial-value', 'list']} {...field} />
        </Stack>
      )}
    </div>
  );
}

// ── Custom features ───────────────────────────────────────────────────────────

/** Types a custom feature's value may have (as for properties). */
const DATA_TYPES = ['string', 'int', 'long', 'short', 'byte', 'decimal', 'double', 'float', 'bool', 'dateTime', 'guid', 'char'];

/**
 * Features computed by an expression on the object, e.g. Name + " (" + np(HomeStation.Code) + ")". They are features
 * like the others: forms, lists and lookups can use them. What a file sets overlays the one below field by field.
 */
function CustomFeatures({ entity, languages, origin, own, below, onChange }: Omit<FieldProps, 'path'> & {
  entity: UiEntity; languages: string[]; origin: (unit: string) => ReactNode;
}) {
  const names = entity.members.filter(m => m.kind === 'custom').map(m => m.name).sort();
  const [chosen, setChosen] = useState<string | null>(names[0] ?? null);
  const field = { own, below, onChange };
  const at = (...rest: string[]) => ['customFeatures', chosen!, ...rest];
  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list">
        <Group mb="xs">
          <AddNamed label="Add custom feature" taken={entity.members.map(m => m.name)}
            onAdd={name => { onChange(o => set(o, ['customFeatures', name], { expression: '""' })); setChosen(name); }} />
        </Group>
        {names.map(n => (
          <NavLink key={n} label={n} active={n === chosen} onClick={() => setChosen(n)}
            rightSection={get(own ?? undefined, ['customFeatures', n]) !== undefined && <span className={entity.origins[`customFeatures/${n}`] ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />} />
        ))}
        {names.length === 0 && <Text size="xs" c="dimmed" p="xs">None yet.</Text>}
      </Stack>
      {chosen && names.includes(chosen) && (
        <Stack key={chosen} gap="sm" style={{ flex: 1 }}>
          <Group justify="space-between">
            <Group gap={6}><Title order={5}>{chosen}</Title>{origin(`customFeatures/${chosen}`)}</Group>
            {get(own ?? undefined, ['customFeatures', chosen]) !== undefined &&
              <Button size="xs" variant="subtle" color="red" onClick={() => onChange(o => set(o, ['customFeatures', chosen], undefined))}>
                {get(below, ['customFeatures', chosen]) === undefined ? 'Delete it' : 'Remove all set here'}</Button>}
          </Group>
          <ValueField label="Expression" kind="textarea" path={at('expression')} {...field} />
          <Text size="xs" c="dimmed">On the object, e.g. Name + " (" + np(HomeStation.Code) + ")": its features, np(...) where a reference may be empty.</Text>
          <Group grow align="flex-end">
            <ValueField label="Data type" kind="select" data={DATA_TYPES} path={at('data-type')} {...field} />
            <ValueField label="Control" kind="suggest" data={CONTROLS} path={at('gui')} {...field} />
            <ValueField label="Computed again on every change" kind="bool" path={at('style', 'auto-update')} {...field} />
          </Group>
          <TextsField label="Title" languages={languages} path={at('style', 'title')} {...field} />
          <Group grow align="flex-end">
            <ValueField label="Width" kind="number" path={at('style', 'width')} {...field} />
            <ValueField label="Format" kind="text" path={at('style', 'format')} {...field} />
          </Group>
          <OtherStyles path={at('style')} known={['title', 'width', 'format', 'auto-update']} {...field} />
        </Stack>
      )}
    </div>
  );
}

// ── Lists, forms and lookups: named units the file sets as a whole ───────────

type UnitSection = 'lists' | 'forms' | 'lookups';

/**
 * The named units of a section, the chosen one's editor beside them. A unit belongs whole to the file that sets it:
 * changing one from below makes it the file's own copy; removing that shows the one from below again.
 */
function Units({ section, noun, entity, own, below, onChange, origin, make, children }: Omit<FieldProps, 'path'> & {
  section: UnitSection; noun: string; entity: UiEntity; origin: (unit: string) => ReactNode;
  /** A new unit's first content. */
  make: () => YamlObject;
  /** The chosen unit's editor: its value, a change to it, the fields' context (its own value if the file sets it, its value below). */
  children: (unit: { name: string; value: YamlObject; edit: (step: (u: YamlObject) => void) => void; field: Omit<FieldProps, 'path'> }) => ReactNode;
}) {
  const names = [...new Set([...Object.keys((get(below, [section]) as YamlObject) ?? {}), ...Object.keys((get(own ?? undefined, [section]) as YamlObject) ?? {})])].sort();
  const [chosen, setChosen] = useState<string | null>(names[0] ?? null);
  const e = chosen ? effective(own, below, [section, chosen]) : null;
  const value = (isObject(e?.value) ? e!.value : {}) as YamlObject;
  const edit = (step: (u: YamlObject) => void) => onChange(o => {
    const copy = structuredClone(value);
    step(copy);
    set(o, [section, chosen!], copy);
  });
  const field = { own: e?.here ? value : null, below: (get(below, [section, chosen ?? '']) as YamlObject) ?? {}, onChange: edit };
  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list">
        <Group mb="xs">
          <AddNamed label={`Add ${noun}`} taken={names} onAdd={name => { onChange(o => set(o, [section, name], make())); setChosen(name); }} />
        </Group>
        {names.map(n => (
          <NavLink key={n} label={n} active={n === chosen} onClick={() => setChosen(n)}
            rightSection={get(own ?? undefined, [section, n]) !== undefined && <span className={entity.origins[`${section}/${n}`] ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />} />
        ))}
        {names.length === 0 && <Text size="xs" c="dimmed" p="xs">None yet.</Text>}
      </Stack>
      {chosen && e && (
        <Stack key={chosen} gap="sm" style={{ flex: 1, minWidth: 0 }}>
          <Group justify="space-between">
            <Group gap={6}><Title order={5}>{chosen}</Title><Origin here={e.here} below={e.below} />{origin(`${section}/${chosen}`)}</Group>
            {e.here
              ? <Button size="xs" variant="subtle" color="red" onClick={() => onChange(o => set(o, [section, chosen], undefined))}>
                {e.below === undefined ? 'Delete it' : 'Remove all set here'}</Button>
              : <Text size="xs" c="dimmed">From below; a change makes it this layer's own {noun}.</Text>}
          </Group>
          {children({ name: chosen, value, edit, field })}
        </Stack>
      )}
    </div>
  );
}

const move = <T,>(items: T[], i: number, by: number) => { const copy = [...items]; const [x] = copy.splice(i, 1); copy.splice(i + by, 0, x); return copy; };

/** An order: features, each ascending or descending (Name desc). */
function OrderBy({ value, sortable, onChange }: { value: string[]; sortable: string[]; onChange: (order: string[] | undefined) => void }) {
  const put = (order: string[]) => onChange(order.length ? order : undefined);
  return (
    <div>
      <Group justify="space-between" mb={4}>
        <Text size="sm" fw={500}>Order by</Text>
        <AddChoice label="Add sort feature" data={sortable.filter(f => !value.some(o => o.split(' ')[0] === f))} onAdd={v => put([...value, v])} />
      </Group>
      {value.map((o, i) => {
        const [feature, dir] = o.split(' ');
        return (
          <Group key={`${o}-${i}`} gap="xs" wrap="nowrap" mb={4}>
            <Text size="sm" style={{ flex: 1 }}>{feature}</Text>
            <Checkbox size="xs" label="descending" checked={dir === 'desc'}
              onChange={ev => { const desc = ev.currentTarget.checked; put(value.map((x, j) => (j === i ? `${feature}${desc ? ' desc' : ''}` : x))); }} />
            <ActionIcon size="sm" variant="subtle" color="gray" disabled={i === 0} onClick={() => put(move(value, i, -1))}>↑</ActionIcon>
            <ActionIcon size="sm" variant="subtle" color="red" title="Remove" onClick={() => put(value.filter((_, j) => j !== i))}>✕</ActionIcon>
          </Group>
        );
      })}
    </div>
  );
}

const strings = (v: Yaml | undefined) => (Array.isArray(v) ? v.map(x => String(x)) : []);
const sortableOf = (entity: UiEntity) => entity.members.filter(m => m.kind === 'property' || m.kind === 'custom').map(m => m.name);

/** The names of the entity's lists or forms, of this layer's file and below. */
const namesOf = ({ own, below }: Pick<FieldProps, 'own' | 'below'>, section: 'lists' | 'forms') =>
  [...new Set([below, own ?? undefined].flatMap(from => Object.keys((get(from, [section]) as YamlObject) ?? {})))].sort();

function Lists({ entity, languages, ...props }: Omit<FieldProps, 'path'> & { entity: UiEntity; languages: string[]; origin: (unit: string) => ReactNode }) {
  const features = entity.members.map(m => m.name);
  const sortable = sortableOf(entity);
  const lists = namesOf(props, 'lists');
  return (
    <Units section="lists" noun="list" entity={entity} make={() => ({ columns: sortable.slice(0, 3) })} {...props}>
      {({ name, value: list, edit, field }) => {
        const columns = (Array.isArray(list.columns) ? list.columns : []).map(columnOf);
        const write = (cs: typeof columns) => cs.map(x => column(x.name, x.style));
        return <>
          <TextsField label="Title" languages={languages} path={['style', 'title']} {...field} />
          <div>
            <Group justify="space-between" mb={4}>
              <Text size="sm" fw={500}>Columns</Text>
              <AddChoice label="Add column" data={features.filter(f => !columns.some(c => c.name === f))} onAdd={v => edit(l => { l.columns = [...write(columns), v]; })} />
            </Group>
            {columns.map((c, i) => (
              <Group key={c.name} gap="xs" wrap="nowrap" mb={4}>
                <Text size="sm" style={{ flex: 1 }}>{c.name}</Text>
                <NumberInput size="xs" w={110} placeholder="width" value={typeof c.style?.width === 'number' ? c.style.width : ''}
                  onChange={v => edit(l => {
                    const style = { ...(c.style ?? {}) };
                    if (typeof v === 'number') style.width = v; else delete style.width;
                    l.columns = columns.map((x, j) => (j === i ? column(x.name, style) : column(x.name, x.style)));
                  })} />
                <ActionIcon size="sm" variant="subtle" color="gray" disabled={i === 0} title="Left" onClick={() => edit(l => { l.columns = write(move(columns, i, -1)); })}>↑</ActionIcon>
                <ActionIcon size="sm" variant="subtle" color="gray" disabled={i === columns.length - 1} title="Right" onClick={() => edit(l => { l.columns = write(move(columns, i, 1)); })}>↓</ActionIcon>
                <ActionIcon size="sm" variant="subtle" color="red" title="Remove" onClick={() => edit(l => { l.columns = write(columns.filter((_, j) => j !== i)); })}>✕</ActionIcon>
              </Group>
            ))}
          </div>
          <OrderBy value={strings(list.orderBy)} sortable={sortable} onChange={o => edit(l => set(l, ['orderBy'], o))} />
          <MultiSelect size="xs" label="Group by" searchable data={features} value={strings(list.groupBy)} onChange={v => edit(l => set(l, ['groupBy'], v.length ? v : undefined))} />
          <Group grow align="flex-end">
            <ValueField label="Rows per page" kind="number" path={['style', 'list-page-length']} {...field} />
            <ValueField label="Sortable by the user" kind="bool" path={['style', 'sortable']} {...field} />
          </Group>
          <ValueField label="On small screens show instead" kind="select" data={lists.filter(l => l !== name)} path={['style', 'mobile-alternative']} {...field} />
        </>;
      }}
    </Units>
  );
}

function Forms({ entity, languages, ...props }: Omit<FieldProps, 'path'> & { entity: UiEntity; languages: string[]; origin: (unit: string) => ReactNode }) {
  // The preview's language: the first one that is not the fallback, if there is one.
  const [language, setLanguage] = useState(languages.find(l => l) ?? '');
  const forms = namesOf(props, 'forms');
  const titleOf = (feature: string) => {
    const title = effective(props.own, props.below, ['features', feature, 'style', 'title']).value;
    return textOf(title, language) ?? textOf(title, '') ?? feature;
  };
  return (
    <Units section="forms" noun="form" entity={entity} make={() => ({ items: sortableOf(entity).slice(0, 3).map(f => ({ feature: f })) })} {...props}>
      {({ name, value, edit, field }) => <>
        <ValueField label="On small screens show instead" kind="select" data={forms.filter(f => f !== name)} path={['style', 'mobile-alternative']} {...field} />
        <Group gap="xs">
          <Text size="xs" c="dimmed">Preview in</Text>
          <Select size="xs" w={90} allowDeselect={false} data={languages.map(l => ({ value: l, label: languageTitle(l) }))} value={language} onChange={v => setLanguage(v ?? '')} />
          <Text size="xs" c="dimmed">Drag to place and move; click to choose.</Text>
        </Group>
        <FormBuilder form={value} members={entity.members} forms={forms.filter(f => f !== name)} languages={languages} language={language} titleOf={titleOf} onChange={edit} />
      </>}
    </Units>
  );
}

/** A lookup replaces the one below unless it says overlay: then only what it sets changes. */
function Lookups({ entity, ...props }: Omit<FieldProps, 'path'> & { entity: UiEntity; origin: (unit: string) => ReactNode }) {
  const features = entity.members.map(m => m.name);
  const texts = entity.members.filter(m => m.kind === 'property' && (m.type === 'String' || m.type === 'LocalizedString')).map(m => m.name);
  const lists = Object.keys((get(props.below, ['lists']) as YamlObject) ?? {}).concat(Object.keys((get(props.own ?? undefined, ['lists']) as YamlObject) ?? {}));
  return (
    <Units section="lookups" noun="lookup" entity={entity} make={() => ({ textFilter: texts.slice(0, 1) })} {...props}>
      {({ value, edit, field }) => {
        // Filter features are names, or { name, ... } where more is set: those keep what they have.
        const filters = (Array.isArray(value.filterFeatures) ? value.filterFeatures : []);
        const filterNames = filters.map(f => (typeof f === 'string' ? f : String(get(f, ['name']) ?? '')));
        return <>
          <Checkbox size="xs" label="Overlay: change only what is set here of the lookup below (else it replaces it)" checked={value.overlay === true}
            onChange={ev => { const on = ev.currentTarget.checked; edit(l => set(l, ['overlay'], on ? true : undefined)); }} />
          <MultiSelect size="xs" label="Quick search in (text properties)" searchable data={texts} value={strings(value.textFilter)}
            onChange={v => edit(l => set(l, ['textFilter'], v.length ? v : undefined))} />
          <MultiSelect size="xs" label="Filters the user can fill in" searchable data={features} value={filterNames}
            onChange={v => edit(l => set(l, ['filterFeatures'], v.length ? v.map(n => filters.find(f => (typeof f === 'string' ? f : get(f, ['name'])) === n) ?? n) : undefined))} />
          <OrderBy value={strings(value.orderBy)} sortable={sortableOf(entity)} onChange={o => edit(l => set(l, ['orderBy'], o))} />
          <Group grow align="flex-end">
            <ValueField label="List that shows the objects" kind="select" data={[...new Set(lists)]} path={['style', 'list']} {...field} />
            <ValueField label="Filter in code (registered name)" kind="text" path={['filter']} {...field} />
          </Group>
          <ValueField label="Filter expression (run in the database), e.g. Region != null" kind="text" path={['filterExpression']} {...field} />
          <TagsInput size="xs" label="Values (for a value feature: the values it may take)" value={strings(value.items)}
            onChange={v => edit(l => set(l, ['items'], v.length ? v : undefined))} />
        </>;
      }}
    </Units>
  );
}

// ── Workflows, rules and events ───────────────────────────────────────────────

function LogicEntity({ kind, entity, own, languages, path, entities, saved, onChange, onDiff }: {
  kind: UiKind; entity: UiEntity; own: YamlObject | null; languages: string[]; path: string; entities: UiEntity[]; saved: boolean;
  onChange: (step: (own: YamlObject) => void) => void; onDiff: (unit: string) => void;
}) {
  const origin = (unit: string) => <UnitOrigin unit={unit} entity={entity} own={own} onDiff={onDiff} />;
  if (entity.viewModel && kind !== 'rules')
    return <Text c="dimmed" size="sm" p="md">{entity.fullName} is a view model and has no {kind}. Choose an entity on the right.</Text>;
  return (
    <Stack p="md" gap="sm">
      <div>
        <Title order={4}>{entity.fullName.split('.').pop()}</Title>
        <Text size="xs" c="dimmed">{entity.fullName}</Text>
      </div>
      {kind === 'rules' && <RulesEditor entity={entity} own={own} languages={languages} origin={origin} onChange={onChange} />}
      {kind === 'events' && <EventsEditor entity={entity} entities={entities} own={own} languages={languages} origin={origin} onChange={onChange} />}
      {kind === 'workflows' && <WorkflowsEditor path={path} entity={entity} entities={entities} own={own} languages={languages} saved={saved} origin={origin} onChange={onChange} />}
    </Stack>
  );
}

// ── Overrides ─────────────────────────────────────────────────────────────────

/** The lower layer (the highest that sets it) whose unit this layer's file overrides, with the diff; nothing if it overrides none. */
function UnitOrigin({ unit, entity, own, onDiff }: { unit: string; entity: UiEntity; own: YamlObject | null; onDiff: (unit: string) => void }) {
  if (!overridesOf(entity, own).includes(unit)) return null;
  return (
    <Group gap={2} wrap="nowrap">
      <Badge size="xs" color="orange" variant="light">overrides {entity.origins[unit]}</Badge>
      <Button size="compact-xs" variant="subtle" color="orange" onClick={() => onDiff(unit)}>Diff</Button>
    </Group>
  );
}

/** What a unit is below (the highest lower layer named) and what it becomes with this layer's file, line by line. */
function DiffView({ entity, unit, own, layer }: { entity: UiEntity; unit: string; own: YamlObject | null; layer: string }) {
  const below = unitValue(entity.below, unit);
  const mine = unitValue(own ?? undefined, unit);
  const lines = diffLines(toYaml(below, true), toYaml(resultOf(unit, below, mine), true));
  return (
    <Stack gap="xs">
      <Text size="sm">
        <Text span c="red.8">− below (highest: {entity.origins[unit]})</Text>{'  '}<Text span c="green.8">+ with {layer}</Text>
      </Text>
      <pre className="ui-diff">
        {lines.map((l, i) => <div key={i} className={`ui-diff-${l.kind}`}>{l.kind === 'new' ? '+ ' : l.kind === 'gone' ? '− ' : '  '}{l.text}</div>)}
      </pre>
      <Text size="xs" c="dimmed">What {layer}'s UI file sets for it:</Text>
      <pre className="ui-diff">{toYaml(mine).join('\n')}</pre>
    </Stack>
  );
}
