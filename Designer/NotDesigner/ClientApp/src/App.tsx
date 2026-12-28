import { useEffect, useRef, useState, type DragEvent, type KeyboardEvent } from 'react';
import {
  ActionIcon, Alert, AppShell, Badge, Button, Card, Checkbox, Code, DEFAULT_THEME, Group, Modal, Radio, SegmentedControl, Select, Stack, Table, Tabs, Text, Textarea,
  TextInput, Title, Tooltip, UnstyledButton,
} from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { AddChoice, AddForm } from './AddButton';
import { ModelDesigner } from './Model';
import { UiDesigner } from './Ui';
import { LogicDesigner } from './Logic';
import { IconCard } from './IconCard';
import { AndroidCard, AppIdInput, suggestedAppId } from './AndroidCard';
import { UpdateScriptsDialog, UpdateScriptsRunning, useUpdateScripts } from './UpdateScripts';
import { FilesRevision, useLeave, useUnsaved } from './files';
import { cssColor, DEFAULT_ACCENT, isObject, textOf } from './uiState';
import { ColorField } from '../../../../Client/src/controls/ColorField';
import { TranslationsField } from '../../../../Client/src/controls/TranslationsField';
import { api, modules, type Defaults, type FrameworkVersion, type Language, type ModuleFound, type ModuleSource, type ModuleSummary, type ProjectData, type ProjectSummary, type Recent, type UiAccent } from './api';

// ── Recent projects ───────────────────────────────────────────────────────────

/** Where the browser kept the list before the designer kept it for the user (a browser keeps one per address, i.e. port). */
const OLD_RECENT = 'not-designer.recent';

/** The folder a project file is in (its project's folder), e.g. Shop for C:\projects\Shop\shop.notproject. */
function folderOf(path: string) {
  const parts = path.split(/[\\/]/).filter(Boolean);
  return (parts.at(-1)?.endsWith('.notproject') ? parts.at(-2) : parts.at(-1)) ?? path;
}

/** The user's list; one this browser kept before goes into it once. */
async function loadRecent(): Promise<Recent[]> {
  const old = localStorage.getItem(OLD_RECENT);
  if (old) {
    localStorage.removeItem(OLD_RECENT);
    try {
      const stored: unknown[] = JSON.parse(old);
      // Earlier designers kept only the paths. The oldest first, so the newest ends up first.
      for (const r of stored.map(r => typeof r === 'string' ? { path: r, name: folderOf(r), version: null } : r as Recent).reverse())
        await api.remember(r);
    } catch {
      // a broken list is dropped
    }
  }
  return api.recent();
}

// ── The page's address ────────────────────────────────────────────────────────
// It names the project shown (?project=C:\projects\Shop\shop.notproject), so every browser tab can show one of its own,
// reloading keeps it, and a project opens in a new tab like any link.

const PARAM = 'project';

function projectInAddress() {
  return new URL(location.href).searchParams.get(PARAM);
}

/** The address of a project's page; null: the start page. */
function addressOf(path: string | null) {
  const url = new URL(location.href);
  url.search = '';
  if (path) url.searchParams.set(PARAM, path);
  return url.pathname + url.search;
}

/** A click that opens a link elsewhere (new tab or window) instead of here. */
const elsewhere = (e: React.MouseEvent) => e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0;

/** The designer: create a project or open one, then see the modules it builds on and edit it. */
export function App() {
  const [project, setProject] = useState<ProjectSummary | null>(null);
  const [opening, setOpening] = useState<string | null>(projectInAddress);
  const [revision, setRevision] = useState(0);
  const [log, setLog] = useState<string[]>([]);
  const [created, setCreated] = useState(false);
  const [defaults, setDefaults] = useState<Defaults | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => { api.defaults().then(setDefaults).catch(e => setProblem((e as Error).message)); }, []);
  const show = (p: ProjectSummary, created: string[] = []) => {
    void api.remember({ path: p.path, name: p.name, version: p.version, kind: p.kind }).catch(() => { /* the list is only a help */ });
    if (projectInAddress() !== p.path) history.pushState(null, '', addressOf(p.path));
    setProject(p); setLog(created); setCreated(created.length > 0);
  };
  const changed = (p: ProjectSummary, done: string[]) => {
    void api.remember({ path: p.path, name: p.name, version: p.version, kind: p.kind }).catch(() => { /* the list is only a help */ });
    setProject(p); setLog(done); setCreated(false);
  };
  const leave = useLeave();
  const close = () => leave(() => { history.pushState(null, '', addressOf(null)); setProject(null); });
  const shown = useRef<string | null>(null);
  shown.current = project?.path ?? null;

  // The project the address names: when the page loads, and when the browser goes back or forth (from a project with
  // unsaved changes only once the user agrees to drop them; else the address names the project again).
  useEffect(() => {
    const follow = () => {
      const path = projectInAddress();
      if (!path) { setProject(null); return; }
      setOpening(path);
      api.open(path).then(p => show(p))
        .catch(e => { setProblem(`${folderOf(path)}: ${(e as Error).message}`); setProject(null); history.replaceState(null, '', addressOf(null)); })
        .finally(() => setOpening(null));
    };
    follow();
    const moved = () => {
      const left = shown.current;
      if (projectInAddress() === left) follow();
      else leave(follow, () => history.pushState(null, '', addressOf(left)));
    };
    window.addEventListener('popstate', moved);
    return () => window.removeEventListener('popstate', moved);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once: follow reads the address itself
  }, []);

  useEffect(() => { document.title = project ? `${project.name} · NotDesigner` : 'NotDesigner'; }, [project]);

  // Changes of the project's files outside this page: the designers load them again, the overview too.
  const path = project?.path;
  useEffect(() => {
    if (!path) return;
    return api.watch(path, () => {
      setRevision(r => r + 1);
      api.open(path).then(p => setProject(current => current?.path === path ? p : current)).catch(() => { /* the designers say what is wrong */ });
    });
  }, [path]);

  return (
    <AppShell header={{ height: 56 }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between">
          <Group gap="xs">
            <Title order={4}>NotDesigner</Title>
            {defaults?.version && <Badge variant="light" color="gray" tt="none" title="Framework version">{defaults.version}</Badge>}
          </Group>
          {project && <Button size="xs" variant="subtle" component="a" href={addressOf(null)}
            onClick={(e: React.MouseEvent) => { if (!elsewhere(e)) { e.preventDefault(); close(); } }}>Projects</Button>}
        </Group>
      </AppShell.Header>
      <AppShell.Main>
        <FilesRevision.Provider value={revision}>
          {project ? <ProjectView key={project.path} project={project} log={log} created={created} onChanged={changed} />
            : opening ? <Text c="dimmed">Opening {folderOf(opening)}…</Text>
            : <Start defaults={defaults} problem={problem} setProblem={setProblem} onOpen={show} />}
        </FilesRevision.Provider>
      </AppShell.Main>
    </AppShell>
  );
}

// ── Start page ────────────────────────────────────────────────────────────────

/** New and Open at the top, the projects opened last below (each a link: Ctrl+click opens it in a new tab). */
function Start({ defaults, problem, setProblem, onOpen }: {
  defaults: Defaults | null; problem: string | null; setProblem: (problem: string | null) => void;
  onOpen: (p: ProjectSummary, log?: string[]) => void;
}) {
  const [dialog, setDialog] = useState<'new' | 'open' | null>(null);
  const [recent, setRecent] = useState<Recent[] | null>(null);
  useEffect(() => { loadRecent().then(setRecent).catch(e => { setRecent([]); setProblem((e as Error).message); }); }, [setProblem]);

  const open = (r: Recent) => api.open(r.path).then(onOpen).catch(e => setProblem(`${r.name}: ${(e as Error).message}`));
  const forget = (r: Recent) => api.forget(r.path).then(setRecent).catch(e => setProblem((e as Error).message));

  return (
    <Stack maw={720} mx="auto">
      <Group justify="space-between">
        <Title order={3}>Projects</Title>
        <Group gap="xs">
          <Button onClick={() => setDialog('new')} disabled={!defaults}>New project</Button>
          <Button variant="light" onClick={() => setDialog('open')}>Open</Button>
        </Group>
      </Group>
      {problem && <Alert color="red" withCloseButton onClose={() => setProblem(null)}>{problem}</Alert>}
      <Card withBorder p={0}>
        {recent === null ? null : recent.length === 0 ? (
          <Text c="dimmed" size="sm" p="md">No projects yet: create a new one, or open one that is there.</Text>
        ) : recent.map(r => (
          <Group key={r.path} className="designer-recent" justify="space-between" wrap="nowrap" px="md" py="sm">
            <Tooltip label={r.path} openDelay={300} position="bottom-start">
              <UnstyledButton component="a" href={addressOf(r.path)} style={{ flex: 1 }}
                onClick={(e: React.MouseEvent) => { if (!elsewhere(e)) { e.preventDefault(); void open(r); } }}>
                <Group gap="sm">
                  <Text fw={500}>{r.name}</Text>
                  {r.version && <Badge variant="light" size="sm">{r.version}</Badge>}
                  {r.kind === 'module' && <Badge variant="outline" color="grape" size="sm">module</Badge>}
                </Group>
              </UnstyledButton>
            </Tooltip>
            <ActionIcon variant="subtle" color="gray" title="Remove from the list" onClick={() => void forget(r)}>✕</ActionIcon>
          </Group>
        ))}
      </Card>
      <Modal opened={dialog === 'new'} onClose={() => setDialog(null)} title="New project" size="lg">
        {defaults && <NewProjectForm defaults={defaults} onCreated={onOpen} />}
      </Modal>
      <Modal opened={dialog === 'open'} onClose={() => setDialog(null)} title="Open project">
        <OpenProjectForm onOpen={onOpen} />
      </Modal>
    </Stack>
  );
}

function NewProjectForm({ defaults, onCreated }: { defaults: Defaults; onCreated: (p: ProjectSummary, log: string[]) => void }) {
  const [name, setName] = useState('');
  const [namespace, setNamespace] = useState('');
  const [folder, setFolder] = useState(defaults.folder);
  const [kind, setKind] = useState<'Application' | 'Module'>('Application');
  const [database, setDatabase] = useState<'Sqlite' | 'PostgreSql'>('Sqlite');
  const [android, setAndroid] = useState(false);
  const [appId, setAppId] = useState<string | null>(null);   // null: follows the namespace
  const appIdNow = appId ?? suggestedAppId(namespace || name);
  const [source, setSource] = useState<'git' | 'folder'>(defaults.git ? 'git' : 'folder');
  const [git, setGit] = useState(defaults.git ?? '');
  const [branch, setBranch] = useState<string | null>(null);
  const versions = useVersions(source === 'git' ? git : '', branch, setBranch);
  const [path, setPath] = useState(defaults.frameworkPath ?? '');
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const create = async () => {
    setBusy(true); setProblem(null);
    try {
      const created = await api.create({
        kind, folder, name, namespace: namespace || null, database, androidAppId: kind === 'Application' && android ? appIdNow : null,
        framework: source === 'git' ? { git, branch: branch ?? undefined } : { path },
      });
      onCreated(created.project, created.log);
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <form onSubmit={e => { e.preventDefault(); void create(); }}>
      <Stack>
        {problem && <Alert color="red">{problem}</Alert>}
        <div>
          <SegmentedControl fullWidth value={kind} onChange={v => setKind(v as 'Application' | 'Module')}
            data={[{ value: 'Application', label: 'Application' }, { value: 'Module', label: 'Module' }]} />
          <Text size="xs" c="dimmed" mt={4}>
            {kind === 'Application' ? 'Hosted on its own, with the modules it builds on; other projects may build on it, too.'
              : 'Layers that other projects build on (like Security); never hosted on its own.'}
          </Text>
        </div>
        <TextInput label="Name" placeholder={kind === 'Application' ? 'Shop' : 'Contacts'} value={name} onChange={e => setName(e.currentTarget.value)} required data-autofocus />
        <TextInput label="Namespace" placeholder={name || 'Acme.Shop'} description="Default: the name" value={namespace} onChange={e => setNamespace(e.currentTarget.value)} />
        <TextInput label="Folder" description={`The project goes into ${folder || '…'}${name ? `/${name}` : ''}`} value={folder} onChange={e => setFolder(e.currentTarget.value)} required />
        {kind === 'Application' && (
          <div>
            <Text size="sm" fw={500} mb={4}>Database</Text>
            <SegmentedControl value={database} onChange={v => setDatabase(v as 'Sqlite' | 'PostgreSql')} data={[{ value: 'Sqlite', label: 'SQLite' }, { value: 'PostgreSql', label: 'PostgreSQL' }]} />
          </div>
        )}
        {kind === 'Application' && (
          <Checkbox label="Set up an Android app" description="The same client, packed for phones. It can also be added or removed later." checked={android} onChange={e => setAndroid(e.currentTarget.checked)} />
        )}
        {kind === 'Application' && android && <AppIdInput value={appIdNow} onChange={setAppId} />}
        <div>
          <Text size="sm" fw={500} mb={4}>Framework</Text>
          <SegmentedControl value={source} onChange={v => setSource(v as 'git' | 'folder')} data={[{ value: 'git', label: 'Git submodule' }, { value: 'folder', label: 'Folder' }]} />
        </div>
        {source === 'git' ? (
          <Group align="flex-start" wrap="nowrap">
            <TextInput label="Repository" style={{ flex: 2 }} value={git} onChange={e => setGit(e.currentTarget.value)} required />
            <Select label="Version" style={{ flex: 1 }} required allowDeselect={false} value={branch} onChange={setBranch}
              data={versions.list.map(v => ({ value: v.branch, label: v.name }))}
              placeholder={versions.loading ? 'Loading…' : versions.list.length === 0 ? 'None yet' : undefined}
              description={!versions.loading && !versions.problem && versions.list.length === 0 && !versions.experimental ? 'No release yet: tick Experimental for main.' : undefined}
              error={versions.problem ?? undefined} inputWrapperOrder={['label', 'input', 'description', 'error']} />
            <Checkbox label="Experimental" mt={34} checked={versions.experimental} onChange={e => versions.setExperimental(e.currentTarget.checked)} />
          </Group>
        ) : (
          <TextInput label="Framework folder" value={path} onChange={e => setPath(e.currentTarget.value)} required />
        )}
        <Group justify="flex-end"><Button type="submit" loading={busy}>Create</Button></Group>
      </Stack>
    </form>
  );
}

/**
 * The framework's versions in the repository, loaded again shortly after it changes or experimental is ticked; keeps
 * the chosen version while it is still there, else chooses the newest.
 */
function useVersions(git: string, branch: string | null, setBranch: (branch: string | null) => void) {
  const [experimental, setExperimental] = useState(false);
  const [list, setList] = useState<FrameworkVersion[]>([]);
  const [loading, setLoading] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const [repository] = useDebouncedValue(git.trim(), 400);

  useEffect(() => {
    setList([]); setProblem(null);
    if (!repository) return;
    let cancelled = false;
    setLoading(true);
    api.versions(repository, experimental)
      .then(found => { if (cancelled) return; setList(found); if (!found.some(v => v.branch === branch)) setBranch(found[0]?.branch ?? null); })
      .catch(e => !cancelled && setProblem((e as Error).message))
      .finally(() => !cancelled && setLoading(false));
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the chosen version only decides what stays chosen
  }, [repository, experimental]);

  return { list, loading, problem, experimental, setExperimental };
}

function OpenProjectForm({ onOpen }: { onOpen: (p: ProjectSummary) => void }) {
  const [path, setPath] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const open = () => {
    setBusy(true); setProblem(null);
    api.open(path).then(onOpen).catch(e => setProblem((e as Error).message)).finally(() => setBusy(false));
  };

  return (
    <form onSubmit={e => { e.preventDefault(); open(); }}>
      <Stack>
        {problem && <Alert color="red">{problem}</Alert>}
        <TextInput label="Project file or folder" placeholder="C:\projects\Shop" value={path} onChange={e => setPath(e.currentTarget.value)} required data-autofocus />
        <Group justify="flex-end"><Button type="submit" loading={busy}>Open</Button></Group>
      </Stack>
    </form>
  );
}

function ProjectView({ project, log, created, onChanged }: {
  project: ProjectSummary; log: string[]; created: boolean; onChanged: (p: ProjectSummary, log: string[]) => void;
}) {
  const [adding, setAdding] = useState(false);
  const [removing, setRemoving] = useState<ModuleSummary | null>(null);
  const [tab, setTab] = useState<string | null>('overview');
  const leave = useLeave();
  const scripts = useUpdateScripts(project.path);

  // Modules bring tables, languages columns of localized properties (all but the invariant one; their order does not
  // matter): when they change (here or in the files), the update scripts follow. While a module is being added or removed
  // the files change step by step, so only once that is done.
  const [invariant, ...others] = project.languages;
  const used = JSON.stringify([project.modules.map(m => [m.name, m.version, m.path]), invariant, others.sort()]);
  const covered = useRef(used);
  useEffect(() => {
    if (adding || removing || covered.current === used) return;
    covered.current = used;
    if (project.kind === 'application') scripts.update();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- scripts is given anew each render
  }, [used, adding, removing, project.kind]);
  return (
    <Stack gap="sm" className={tab === 'overview' ? undefined : 'designer-page'}>
      <div>
        <Group gap="sm">
          <Title order={3}>{project.name}</Title>
          {project.version && <Badge variant="light">{project.version}</Badge>}
          <Badge variant="outline" color={project.kind === 'module' ? 'grape' : 'blue'}>{project.kind}</Badge>
        </Group>
        <Text c="dimmed" size="sm">{project.path}</Text>
      </div>
      <Tabs value={tab} onChange={t => t !== tab && leave(() => setTab(t))} keepMounted={false} className={tab === 'overview' ? undefined : 'designer-fill'}>
        <Tabs.List>
          <Tabs.Tab value="overview">Overview</Tabs.Tab>
          <Tabs.Tab value="model">Model</Tabs.Tab>
          <Tabs.Tab value="ui">UI</Tabs.Tab>
          <Tabs.Tab value="logic">Logic</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="overview" pt="sm">
          <Stack>
            {log.length > 0 && (
              <Alert color="green" title={created ? 'Created' : 'Done'} withCloseButton onClose={() => onChanged(project, [])}>
                {created && project.kind === 'application' && (
                  <Text size="sm">Next: build the client (in {project.name}.Web/ClientApp: <Code>npm install</Code>, <Code>npm run build</Code>), then run the host (<Code>dotnet run --project {project.name}.Web</Code>) and sign in as admin/admin.</Text>
                )}
                <Text className="designer-files" mt="xs">{log.map(l => <div key={l}>{l}</div>)}</Text>
              </Alert>
            )}
            <UpdateScriptsRunning scripts={scripts} />
            <DetailsCard key={project.path} project={project} onChanged={onChanged} />
            {project.web && <IconCard project={project} icon={project.web.icon} onChanged={onChanged} />}
            {project.web && <AndroidCard project={project} android={project.web.android} onChanged={onChanged} />}
            <LanguagesCard key={`${project.path} languages`} project={project} onChanged={onChanged} />
            <Card withBorder>
                <Group justify="space-between" mb="xs">
                  <Title order={5}>Modules</Title>
                  <Button size="xs" variant="light" aria-label="Add module" onClick={() => setAdding(true)}>Add</Button>
                </Group>
                <ModuleList modules={project.modules} onRemove={setRemoving} />
              </Card>
            <Modal opened={adding} onClose={() => setAdding(false)} title="Add module" size="xl">
              <AddModule project={project} onAdded={(p, done) => { setAdding(false); onChanged(p, done); }} />
            </Modal>
            {removing && <RemoveModule project={project} module={removing} onClose={() => setRemoving(null)} onRemoved={(p, done) => { setRemoving(null); onChanged(p, done); }} />}
          </Stack>
        </Tabs.Panel>
        <Tabs.Panel value="model" pt="sm" className="designer-fill">
          <ModelDesigner key={project.path} path={project.path} scripts={project.kind === 'application' ? scripts : null} />
        </Tabs.Panel>
        <Tabs.Panel value="ui" pt="sm" className="designer-fill"><UiDesigner path={project.path} /></Tabs.Panel>
        <Tabs.Panel value="logic" pt="sm" className="designer-fill"><LogicDesigner path={project.path} /></Tabs.Panel>
      </Tabs>
      <UpdateScriptsDialog scripts={scripts} />
    </Stack>
  );
}

// ── The project's own data ────────────────────────────────────────────────────

/** Name, version, description and accent colours. Only what is changed here is saved, so changes of the files meanwhile stay. */
function DetailsCard({ project, onChanged }: { project: ProjectSummary; onChanged: (p: ProjectSummary, log: string[]) => void }) {
  const [draft, setDraft] = useState<ProjectData>({});
  const [colors, setColors] = useState<Record<string, string>>({});
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const saved: Required<ProjectData> = {
    name: project.name, version: project.version ?? '', description: project.description ?? '',
  };
  const now = { ...saved, ...draft };
  const keys = (Object.keys(draft) as (keyof ProjectData)[]).filter(k => draft[k] !== saved[k]);
  const accent = Object.fromEntries(Object.entries(colors).filter(([theme, color]) => color !== (textOf(project.accent.own, theme) ?? '')));
  const recolored = Object.keys(accent).length > 0;
  const dirty = keys.length > 0 || recolored;
  const discard = () => { setDraft({}); setColors({}); };
  useUnsaved(dirty);
  const put = (key: keyof ProjectData) => (value: string) => setDraft(d => ({ ...d, [key]: value }));
  const save = async () => {
    setSaving(true); setProblem(null);
    try {
      const changed = await api.change(project.path, { ...Object.fromEntries(keys.map(k => [k, now[k]])), ...(recolored && { accent }) });
      discard();
      onChanged(changed, []);
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setSaving(false);
    }
  };
  return (
    <Card withBorder component="form" onSubmit={e => { e.preventDefault(); if (dirty && !saving) void save(); }}>
      <Group justify="space-between" mb="xs">
        <Title order={5}>Project</Title>
        <Group gap="xs">
          <Button size="xs" variant="subtle" disabled={!dirty || saving} onClick={() => { discard(); setProblem(null); }}>Discard</Button>
          <Button size="xs" type="submit" disabled={!dirty} loading={saving}>Save</Button>
        </Group>
      </Group>
      {problem && <Alert color="red" mb="xs">{problem}</Alert>}
      <Stack gap="sm">
        <Group grow align="flex-end">
          <TextInput label="Name" required value={now.name} onChange={e => put('name')(e.currentTarget.value)} />
          <TextInput label="Version" placeholder="major.feature.fix" value={now.version} onChange={e => put('version')(e.currentTarget.value)} />
          <AccentField accent={project.accent} changes={colors} onChange={setColors} />
        </Group>
        <Textarea label="Description" autosize minRows={3} maxRows={12} value={now.description} onChange={e => put('description')(e.currentTarget.value)} />
      </Stack>
    </Card>
  );
}

/** The top layer's accent colour, by theme as a text by language: that for every theme (Default) counts where a theme has none. */
function AccentField({ accent, changes, onChange }: { accent: UiAccent; changes: Record<string, string>; onChange: (colors: Record<string, string>) => void }) {
  const themes = [...new Set(['', 'dark', ...[accent.own, accent.below].flatMap(v => (isObject(v) ? Object.keys(v) : []))])];
  const values = Object.fromEntries(themes.map(t => [t, changes[t] ?? textOf(accent.own, t) ?? '']));
  // A colour for every theme starts anew: the lower layers' colours of single themes do not count then (as the merger has it).
  const inherited = Object.fromEntries(themes.map(t => [t, (t !== '' && values[''] ? undefined : textOf(accent.below, t)) ?? '']));
  return (
    <TranslationsField label="Accent colour" languages={themes.map(t => ({ code: t, title: t === '' ? 'Default' : `${t[0].toUpperCase()}${t.slice(1)}` }))}
      values={values} inherited={inherited} onChange={onChange}>
      {({ code, value, ...input }) => {
        const below = inherited[code] || (values[''] ? '' : inherited['']);
        const fallback = below || (code !== '' && values['']) || DEFAULT_ACCENT;
        const hint = DEFAULT_THEME.colors[fallback]?.[6] ?? fallback;   // as hex, as the field takes it
        return <ColorField key={code} {...input} value={value} shown={cssColor(value || fallback)}
          placeholder={below && accent.origin ? `${hint} (${accent.origin})` : hint} />;
      }}
    </TranslationsField>
  );
}

// ── Languages ─────────────────────────────────────────────────────────────────

const LANGUAGE_DRAG = 'application/x-not-language';

/** Shows only the text under the mouse while dragging: the browser's own picture of a table row may have the rows around it, too. */
function dragImage(data: DataTransfer, text: string) {
  const image = document.createElement('div');
  image.className = 'designer-drag-image';
  image.textContent = text;
  document.body.append(image);
  data.setDragImage(image, 12, 16);
  setTimeout(() => image.remove());   // the browser has taken its picture by then
}

/**
 * The languages of the application. There is always exactly one invariant language: it is the first of the list, choosing
 * another puts that one first, and it cannot be removed. The others are in the order the application shows them in: their
 * rows are dragged, or moved with the arrow keys on their handle (no button: Firefox starts no drag on one).
 */
function LanguagesCard({ project, onChanged }: { project: ProjectSummary; onChanged: (p: ProjectSummary, log: string[]) => void }) {
  const [draft, setDraft] = useState<string[] | null>(null);
  const [known, setKnown] = useState<Language[]>([]);
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => { api.languages().then(setKnown).catch(e => setProblem((e as Error).message)); }, []);
  const saved = project.languages;
  const now = draft ?? saved;
  const dirty = now.join() !== saved.join();
  useUnsaved(dirty);
  // Languages that lose their columns of localized properties: those removed, and a new invariant one (its texts are the main column's).
  const dropped = project.kind === 'application' ? saved.slice(1).filter(l => l === now[0] || !now.includes(l)) : [];
  const nameOf = (code: string) => known.find(l => l.code === code)?.name ?? code;
  const move = (from: number, to: number) => {
    const next = [...now];
    next.splice(to, 0, ...next.splice(from, 1));
    setDraft(next);
  };
  // The row being dragged, and where it would go: before the row at gap (never above the invariant one).
  const [dragged, setDragged] = useState<string | null>(null);
  const [gap, setGap] = useState<number | null>(null);
  const from = dragged === null ? -1 : now.indexOf(dragged);
  const target = from > 0 && gap !== null && gap !== from && gap !== from + 1 ? gap : null;   // null: it stays where it is
  const dragEnd = () => { setDragged(null); setGap(null); };
  const dragOver = (i: number) => (e: DragEvent<HTMLTableRowElement>) => {
    if (from < 0) return;
    e.preventDefault();
    e.dataTransfer.dropEffect = 'move';
    const row = e.currentTarget.getBoundingClientRect();
    setGap(Math.max(1, e.clientY > row.top + row.height / 2 ? i + 1 : i));
  };
  const drop = (e: DragEvent) => {
    if (from < 0) return;
    e.preventDefault();
    if (target !== null) move(from, target > from ? target - 1 : target);
    dragEnd();
  };
  const moveByKey = (i: number) => (e: KeyboardEvent<HTMLElement>) => {
    const to = e.key === 'ArrowUp' ? i - 1 : e.key === 'ArrowDown' ? i + 1 : i;
    if (to === i) return;
    e.preventDefault();
    if (to < 1 || to >= now.length) return;
    const handle = e.currentTarget;
    move(i, to);
    requestAnimationFrame(() => handle.focus());   // its row may have been moved in the page, which takes the focus away
  };
  const save = async () => {
    setSaving(true); setProblem(null);
    try {
      const changed = await api.change(project.path, { languages: now });
      setDraft(null);
      onChanged(changed, []);
    } catch (e) {
      setProblem((e as Error).message);
    } finally {
      setSaving(false);
    }
  };
  return (
    <Card withBorder>
      <Group justify="space-between" mb="xs">
        <Title order={5}>Languages</Title>
        <Group gap="xs">
          <AddChoice label="Add language" size="xs" data={known.filter(l => !now.includes(l.code)).map(l => ({ value: l.code, label: `${l.name} (${l.code})` }))}
            onAdd={code => setDraft([...now, code])} />
          <Button size="xs" variant="subtle" disabled={!dirty || saving} onClick={() => { setDraft(null); setProblem(null); }}>Discard</Button>
          <Button size="xs" disabled={!dirty} loading={saving} onClick={() => void save()}>Save</Button>
        </Group>
      </Group>
      {problem && <Alert color="red" mb="xs">{problem}</Alert>}
      {(now[0] !== saved[0] || dropped.length > 0) && (
        <Alert color="yellow" mb="xs">
          {now[0] !== saved[0] && <div>Texts without a language, also the stored ones, will count as {nameOf(now[0])} instead of {nameOf(saved[0])}: they are not translated or moved.</div>}
          {dropped.length > 0 && <div>The next update script drops the stored texts in {dropped.map(nameOf).join(', ')}. To keep them, move them in the script.</div>}
        </Alert>
      )}
      <Table>
        <Table.Thead><Table.Tr><Table.Th w={40} /><Table.Th>Language</Table.Th><Table.Th w={100}>Code</Table.Th><Table.Th w={120}>Invariant</Table.Th><Table.Th w={50} /></Table.Tr></Table.Thead>
        <Table.Tbody onDrop={drop} onDragLeave={e => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setGap(null); }}>
          {now.map((code, i) => (
            <Table.Tr key={code} draggable={i > 0} onDragEnter={dragOver(i)} onDragOver={dragOver(i)} onDragEnd={dragEnd}
              onDragStart={e => { setDragged(code); e.dataTransfer.setData(LANGUAGE_DRAG, code); e.dataTransfer.effectAllowed = 'move'; dragImage(e.dataTransfer, nameOf(code)); }}
              className={`designer-language${dragged === code ? ' designer-dragged' : ''}${target === i ? ' designer-drop-above' : target === now.length && i === now.length - 1 ? ' designer-drop-below' : ''}`}>
              <Table.Td>
                {i > 0 && <span role="button" tabIndex={0} className="designer-handle" title="Drag to change the order (or press the up and down keys)" aria-label={`Move ${nameOf(code)}`} onKeyDown={moveByKey(i)}>⠿</span>}
              </Table.Td>
              <Table.Td>{nameOf(code)}</Table.Td>
              <Table.Td><Badge variant="light" tt="none">{code}</Badge></Table.Td>
              <Table.Td><Radio size="xs" name="invariant" checked={i === 0} onChange={() => move(i, 0)} aria-label={`${nameOf(code)} is the invariant language`} /></Table.Td>
              <Table.Td>
                <ActionIcon size="sm" variant="subtle" color="red" disabled={i === 0} title={i === 0 ? 'The invariant language stays: choose another one first' : 'Remove'}
                  onClick={() => setDraft(now.filter(l => l !== code))}>✕</ActionIcon>
              </Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Card>
  );
}

// ── Modules ───────────────────────────────────────────────────────────────────

const SOURCES: Record<ModuleSummary['source'], string> = { Folder: 'Folder', Git: 'Git', Package: 'Package', UserFile: 'Folder (.user file)' };

/** The modules a project uses, the highest on top (as in the model's tree); how each is referenced (with the project it is in, if that has another name), its path on hover. */
function ModuleList({ modules, onRemove }: { modules: ModuleSummary[]; onRemove: (m: ModuleSummary) => void }) {
  if (modules.length === 0) return <Text size="sm" c="dimmed">No modules yet.</Text>;
  return (
    <Table>
      <Table.Thead><Table.Tr><Table.Th>Name</Table.Th><Table.Th>Version</Table.Th><Table.Th>Referenced as</Table.Th><Table.Th w={40} /></Table.Tr></Table.Thead>
      <Table.Tbody>
        {[...modules].reverse().map(m => (
          <Table.Tr key={m.name}>
            <Table.Td>{m.name}</Table.Td>
            <Table.Td>{m.version ? <Badge variant="light" tt="none">{m.version}</Badge> : <Text size="sm" c="dimmed">none</Text>}</Table.Td>
            <Table.Td>
              <Tooltip label={<span className="designer-files">{m.path}</span>} multiline maw={600} events={{ hover: true, focus: true, touch: true }}>
                <Text size="sm" span tabIndex={0}>{SOURCES[m.source]}{m.project !== m.name && ` · ${m.project}`}{m.branch && ` · ${m.branch}`}{m.via && ` · via ${m.via}`}</Text>
              </Tooltip>
            </Table.Td>
            <Table.Td>
              {m.removable && <ActionIcon variant="subtle" color="gray" title={`Remove ${m.project}`} onClick={() => onRemove(m)}>✕</ActionIcon>}
            </Table.Td>
          </Table.Tr>
        ))}
      </Table.Tbody>
    </Table>
  );
}

/** Asks before a module goes: with it the other modules of its project, and in an application their tables. */
function RemoveModule({ project, module, onClose, onRemoved }: {
  project: ProjectSummary; module: ModuleSummary; onClose: () => void; onRemoved: (p: ProjectSummary, log: string[]) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const layers = project.modules.filter(m => m.id === module.id).map(m => m.name);
  const brings = project.modules.some(m => m.via === module.project);
  const remove = () => {
    setBusy(true); setProblem(null);
    modules.remove(project.path, module.id).then(r => onRemoved(r.project, r.log)).catch(e => { setProblem((e as Error).message); setBusy(false); });
  };
  return (
    <Modal opened onClose={() => { if (!busy) onClose(); }} title={`Remove ${module.project}`} centered>
      <Stack gap="sm">
        <Text size="sm">
          Remove {layers.length > 1 ? `${module.project} (${layers.join(', ')})` : module.project} from {project.name}?{brings && ' Modules only it brings along go too.'}
        </Text>
        {project.kind === 'application' && (
          <Alert color="orange">Its tables and their data are deleted at the next app start.</Alert>
        )}
        {problem && <Alert color="red" style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{problem}</Alert>}
        <Group justify="flex-end">
          <Button variant="default" disabled={busy} onClick={onClose} data-autofocus>Cancel</Button>
          <Button color="red" loading={busy} onClick={remove}>Remove</Button>
        </Group>
      </Stack>
    </Modal>
  );
}

/** Search the project's package sources for modules and add one; the sources themselves below. */
function AddModule({ project, onAdded }: { project: ProjectSummary; onAdded: (p: ProjectSummary, log: string[]) => void }) {
  const [text, setText] = useState('');
  const [prerelease, setPrerelease] = useState(false);
  const [found, setFound] = useState<ModuleFound[]>([]);
  const [problems, setProblems] = useState<string[]>([]);
  const [problem, setProblem] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [chosen, setChosen] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const [sourcesChanged, setSourcesChanged] = useState(0);
  const [q] = useDebouncedValue(text.trim(), 300);
  const has = new Set(project.references.map(r => r.id?.toLowerCase()));

  useEffect(() => {
    let cancelled = false;
    setLoading(true); setProblem(null);
    modules.search(project.path, q, prerelease)
      .then(r => { if (!cancelled) { setFound(r.modules); setProblems(r.problems); } })
      .catch(e => !cancelled && setProblem((e as Error).message))
      .finally(() => !cancelled && setLoading(false));
    return () => { cancelled = true; };
  }, [project.path, q, prerelease, sourcesChanged]);

  const add = (m: ModuleFound) => {
    setBusy(m.id); setProblem(null);
    modules.add(project.path, m.id, chosen[m.id] ?? m.versions[0])
      .then(r => onAdded(r.project, r.log)).catch(e => setProblem((e as Error).message)).finally(() => setBusy(null));
  };

  return (
    <Stack>
      {problem && <Alert color="red">{problem}</Alert>}
      <Group align="flex-end">
        <TextInput label="Search" placeholder="Name" style={{ flex: 1 }} value={text} onChange={e => setText(e.currentTarget.value)} data-autofocus />
        <Checkbox label="Prerelease" mb={8} checked={prerelease} onChange={e => setPrerelease(e.currentTarget.checked)} />
      </Group>
      {problems.map(p => <Alert key={p} color="yellow">{p}</Alert>)}
      {loading ? <Text size="sm" c="dimmed">Searching…</Text>
        : found.length === 0 ? <Text size="sm" c="dimmed">No modules in the sources{q && ` for "${q}"`}.</Text> : (
        <Table>
          <Table.Tbody>
            {found.map(m => (
              <Table.Tr key={m.id}>
                <Table.Td>
                  <Text fw={500} title={m.id}>{m.name}</Text>
                  {m.description && <Text size="xs" c="dimmed">{m.description}</Text>}
                </Table.Td>
                <Table.Td><Text size="xs" c="dimmed">{m.sources.join(', ')}</Text></Table.Td>
                <Table.Td w={130}>
                  <Select size="xs" allowDeselect={false} data={m.versions} value={chosen[m.id] ?? m.versions[0]} onChange={v => v && setChosen({ ...chosen, [m.id]: v })} />
                </Table.Td>
                <Table.Td w={90}>
                  {has.has(m.id.toLowerCase()) ? <Text size="sm" c="dimmed">added</Text>
                    : <Button size="xs" loading={busy === m.id} disabled={busy !== null} onClick={() => add(m)}>Add</Button>}
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      )}
      <Sources path={project.path} onChanged={() => setSourcesChanged(n => n + 1)} />
    </Stack>
  );
}

/** The package sources: those of the project's nuget.config can be removed, new ones go there. */
function Sources({ path, onChanged }: { path: string; onChanged: () => void }) {
  const [sources, setSources] = useState<ModuleSource[]>([]);
  const [name, setName] = useState('');
  const [url, setUrl] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => { modules.sources(path).then(setSources).catch(e => setProblem((e as Error).message)); }, [path]);
  const change = (work: Promise<ModuleSource[]>) => work
    .then(s => { setSources(s); setProblem(null); onChanged(); return true; })
    .catch(e => { setProblem((e as Error).message); return false; });

  return (
    <Card withBorder>
      <Group justify="space-between" mb="xs">
        <Title order={6}>Sources</Title>
        <AddForm label="Add source" width={360}>
          {close => (
            <form onSubmit={e => { e.preventDefault(); void change(modules.addSource(path, name, url)).then(ok => { if (ok) { setName(''); setUrl(''); close(); } }); }}>
              <Stack gap="xs">
                <TextInput size="xs" label="Name" value={name} onChange={e => setName(e.currentTarget.value)} required data-autofocus />
                <TextInput size="xs" label="URL or folder" value={url} onChange={e => setUrl(e.currentTarget.value)} required />
                {problem && <Text size="xs" c="red">{problem}</Text>}
                <Group justify="flex-end"><Button size="xs" type="submit">Add</Button></Group>
              </Stack>
            </form>
          )}
        </AddForm>
      </Group>
      {problem && <Alert color="red" mb="xs">{problem}</Alert>}
      <Table>
        <Table.Tbody>
          {sources.map(s => (
            <Table.Tr key={s.name} c={s.enabled ? undefined : 'dimmed'}>
              <Table.Td>{s.name}</Table.Td>
              <Table.Td className="designer-files">{s.url}</Table.Td>
              <Table.Td><Text size="xs" c="dimmed">{s.inProject ? 'project' : 'user'}{s.enabled ? '' : ', disabled'}</Text></Table.Td>
              <Table.Td w={40}>
                {s.inProject && <ActionIcon variant="subtle" color="gray" title="Remove from the project" onClick={() => void change(modules.removeSource(path, s.name))}>✕</ActionIcon>}
              </Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Card>
  );
}
