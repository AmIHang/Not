import { useEffect, useState } from 'react';
import {
  Accordion, ActionIcon, Alert, AppShell, Badge, Button, Card, Checkbox, Code, Group, Modal, SegmentedControl, Select, Stack, Table, Text,
  TextInput, Title, Tooltip, UnstyledButton,
} from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, type Defaults, type FrameworkVersion, type ProjectKind, type ProjectSummary } from './api';

// ── Recent projects ───────────────────────────────────────────────────────────

/** A project opened before, as the start page lists it: its name and version, its path on hover. */
interface Recent { path: string; name: string; version: string | null; kind?: ProjectKind }

const RECENT = 'not-designer.recent';
const MAX_RECENT = 10;

function loadRecent(): Recent[] {
  const stored: unknown[] = JSON.parse(localStorage.getItem(RECENT) ?? '[]');
  // Earlier designers kept only the paths.
  return stored.map(r => typeof r === 'string' ? { path: r, name: folderOf(r), version: null } : r as Recent);
}

/** The folder a project file is in (its project's folder), e.g. Shop for C:\projects\Shop\shop.notproject. */
function folderOf(path: string) {
  const parts = path.split(/[\\/]/).filter(Boolean);
  return (parts.at(-1)?.endsWith('.notproject') ? parts.at(-2) : parts.at(-1)) ?? path;
}

function saveRecent(list: Recent[]) {
  localStorage.setItem(RECENT, JSON.stringify(list.slice(0, MAX_RECENT)));
}

/** The designer: create a project or open one, then see its layers and classes. */
export function App() {
  const [project, setProject] = useState<ProjectSummary | null>(null);
  const [log, setLog] = useState<string[]>([]);
  const [defaults, setDefaults] = useState<Defaults | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  useEffect(() => { api.defaults().then(setDefaults).catch(e => setProblem((e as Error).message)); }, []);
  const show = (p: ProjectSummary, created: string[] = []) => {
    saveRecent([{ path: p.path, name: p.name, version: p.version, kind: p.kind }, ...loadRecent().filter(r => r.path !== p.path)]);
    setProject(p); setLog(created);
  };

  return (
    <AppShell header={{ height: 56 }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between">
          <Group gap="xs">
            <Title order={4}>NotDesigner</Title>
            {defaults?.version && <Badge variant="light" color="gray" tt="none" title="Framework version">{defaults.version}</Badge>}
          </Group>
          {project && <Button size="xs" variant="subtle" onClick={() => setProject(null)}>Projects</Button>}
        </Group>
      </AppShell.Header>
      <AppShell.Main>
        {project ? <ProjectView project={project} log={log} /> : <Start defaults={defaults} problem={problem} setProblem={setProblem} onOpen={show} />}
      </AppShell.Main>
    </AppShell>
  );
}

// ── Start page ────────────────────────────────────────────────────────────────

/** New and Open at the top, the projects opened last below. */
function Start({ defaults, problem, setProblem, onOpen }: {
  defaults: Defaults | null; problem: string | null; setProblem: (problem: string | null) => void;
  onOpen: (p: ProjectSummary, log?: string[]) => void;
}) {
  const [dialog, setDialog] = useState<'new' | 'open' | null>(null);
  const [recent, setRecent] = useState(loadRecent);

  const open = (r: Recent) => api.open(r.path).then(onOpen).catch(e => setProblem(`${r.name}: ${(e as Error).message}`));
  const forget = (r: Recent) => { const rest = recent.filter(x => x.path !== r.path); saveRecent(rest); setRecent(rest); };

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
        {recent.length === 0 ? (
          <Text c="dimmed" size="sm" p="md">No projects yet: create a new one, or open one that is there.</Text>
        ) : recent.map(r => (
          <Group key={r.path} className="designer-recent" justify="space-between" wrap="nowrap" px="md" py="sm">
            <Tooltip label={r.path} openDelay={300} position="bottom-start">
              <UnstyledButton onClick={() => void open(r)} style={{ flex: 1 }}>
                <Group gap="sm">
                  <Text fw={500}>{r.name}</Text>
                  {r.version && <Badge variant="light" size="sm">{r.version}</Badge>}
                  {r.kind === 'module' && <Badge variant="outline" color="grape" size="sm">module</Badge>}
                </Group>
              </UnstyledButton>
            </Tooltip>
            <ActionIcon variant="subtle" color="gray" title="Remove from the list" onClick={() => forget(r)}>✕</ActionIcon>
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
        kind, folder, name, namespace: namespace || null, database,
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

function ProjectView({ project, log }: { project: ProjectSummary; log: string[] }) {
  return (
    <Stack>
      <div>
        <Group gap="sm">
          <Title order={3}>{project.name}</Title>
          {project.version && <Badge variant="light">{project.version}</Badge>}
          <Badge variant="outline" color={project.kind === 'module' ? 'grape' : 'blue'}>{project.kind}</Badge>
        </Group>
        <Text c="dimmed" size="sm">{project.path}</Text>
      </div>
      {log.length > 0 && (
        <Alert color="green" title="Created">
          <Text size="sm">Next: build the client (in {project.name}.Web/ClientApp: <Code>npm install</Code>, <Code>npm run build</Code>), then run the host (<Code>dotnet run --project {project.name}.Web</Code>) and sign in as admin/admin.</Text>
          <Text className="designer-files" mt="xs">{log.map(l => <div key={l}>{l}</div>)}</Text>
        </Alert>
      )}
      {project.references.length > 0 && (
        <Card withBorder>
          <Title order={5} mb="xs">Builds on</Title>
          <Table>
            <Table.Tbody>
              {project.references.map(r => (
                <Table.Tr key={r.name}>
                  <Table.Td>{r.name}{r.version && <Badge ml="xs" variant="light" tt="none">{r.version}</Badge>}</Table.Td>
                  <Table.Td className="designer-files">{r.path ?? ''}</Table.Td>
                  <Table.Td>
                    {!r.path ? <Text size="sm" c="dimmed">package</Text>
                      : r.git ? <Text size="sm">{r.git}{r.branch && <Badge ml="xs" variant="light">{r.branch}</Badge>}</Text>
                      : <Text size="sm" c="dimmed">folder</Text>}
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Card>
      )}
      <Accordion multiple variant="separated" defaultValue={project.layers.filter(l => l.own).map(l => l.name)}>
        {[...project.layers].reverse().map(layer => (
          <Accordion.Item key={layer.name} value={layer.name}>
            <Accordion.Control>
              <Group>
                <Text fw={500}>{layer.name}</Text>
                <Badge variant="light" color={layer.own ? 'blue' : 'gray'}>{layer.own ? 'this project' : 'referenced'}</Badge>
                {layer.name === project.top && <Badge variant="outline">top layer</Badge>}
                <Text size="sm" c="dimmed">{layer.namespace}</Text>
              </Group>
            </Accordion.Control>
            <Accordion.Panel><LayerView layer={layer} /></Accordion.Panel>
          </Accordion.Item>
        ))}
      </Accordion>
    </Stack>
  );
}

function LayerView({ layer }: { layer: ProjectSummary['layers'][number] }) {
  return (
    <Stack gap="sm">
      {layer.dependsOn.length > 0 && <Text size="sm">Depends on {layer.dependsOn.join(', ')}</Text>}
      <Text className="designer-files" c="dimmed">{layer.files.map(f => <div key={f}>{f}</div>)}</Text>
      {layer.classes.length === 0 ? <Text size="sm" c="dimmed">No classes yet.</Text> : (
        <Table striped>
          <Table.Thead>
            <Table.Tr><Table.Th>Class</Table.Th><Table.Th>Base</Table.Th><Table.Th>Properties</Table.Th><Table.Th>Interfaces</Table.Th></Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {layer.classes.map(c => (
              <Table.Tr key={c.fullName}>
                <Table.Td title={c.fullName}>{c.name}</Table.Td>
                <Table.Td>{c.base?.split('.').pop()}</Table.Td>
                <Table.Td>{c.properties}</Table.Td>
                <Table.Td>{c.interfaces.map(i => i.split('.').pop()).join(', ')}</Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      )}
      {layer.extends.length > 0 && <Text size="sm">Extends {layer.extends.map(e => e.split('.').pop()).join(', ')}</Text>}
    </Stack>
  );
}
