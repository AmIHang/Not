/** The designer's server (/api): defaults for a new project, creating and opening projects. */

/** version: the framework version this designer belongs to, e.g. 1.2 or main (a0bc4cd). */
export interface Defaults { folder: string; frameworkPath: string | null; git: string | null; version: string | null }

/** A version of the framework: a branch of its repository (release/1.0 is 1.0); experimental ones are main and the others. */
export interface FrameworkVersion { name: string; branch: string; experimental: boolean }

export interface ClassSummary { name: string; fullName: string; base: string | null; properties: number; interfaces: string[] }
export interface LayerSummary {
  name: string; namespace: string; own: boolean; files: string[]; dependsOn: string[];
  classes: ClassSummary[];
  /** Classes of lower layers this layer adds properties to. */
  extends: string[];
}
/** path null: from its package. */
export interface ReferenceSummary { id: string | null; name: string; version: string | null; path: string | null; git: string | null; branch: string | null }
export interface ProjectSummary { name: string; kind: ProjectKind; version: string | null; path: string; top: string; references: ReferenceSummary[]; layers: LayerSummary[] }

/** An application is hosted; a module only gives layers to other projects. */
export type ProjectKind = 'application' | 'module';

export interface NewProject {
  kind: 'Application' | 'Module'; folder: string; name: string; namespace: string | null; database: 'Sqlite' | 'PostgreSql';
  framework: { path?: string; git?: string; branch?: string };
}

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await fetch(`/api${path}`, {
    method,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const json = await response.json().catch(() => null);
  if (!response.ok) throw new Error(json?.detail ?? json?.title ?? `${response.status} ${response.statusText}`);
  return json as T;
}

export const api = {
  defaults: () => call<Defaults>('GET', '/defaults'),
  versions: (git: string, experimental: boolean) =>
    call<FrameworkVersion[]>('GET', `/versions?git=${encodeURIComponent(git)}&experimental=${experimental}`),
  open: (path: string) => call<ProjectSummary>('GET', `/project?path=${encodeURIComponent(path)}`),
  create: (project: NewProject) => call<{ project: ProjectSummary; log: string[] }>('POST', '/project', project),
};

/** A package source of a project; inProject: in its nuget.config (the designer changes only those). */
export interface ModuleSource { name: string; url: string; enabled: boolean; inProject: boolean }

/** A module of the sources (a NotModule package, id: the project's id), versions newest first. */
export interface ModuleFound { id: string; name: string; description: string | null; versions: string[]; sources: string[] }

const enc = encodeURIComponent;

export const modules = {
  sources: (path: string) => call<ModuleSource[]>('GET', `/sources?path=${enc(path)}`),
  addSource: (path: string, name: string, url: string) => call<ModuleSource[]>('POST', '/sources', { path, name, url }),
  removeSource: (path: string, name: string) => call<ModuleSource[]>('DELETE', `/sources?path=${enc(path)}&name=${enc(name)}`),
  /** Modules matching the text in every enabled source; problems: sources that failed. */
  search: (path: string, q: string, prerelease: boolean) =>
    call<{ modules: ModuleFound[]; problems: string[] }>('GET', `/modules?path=${enc(path)}&q=${enc(q)}&prerelease=${prerelease}`),
  /** Lets the project build on the module: reference, dependsOn of its top layer, package references, restore. */
  add: (path: string, id: string, version: string) => call<{ project: ProjectSummary; log: string[] }>('POST', '/modules', { path, id, version }),
};
