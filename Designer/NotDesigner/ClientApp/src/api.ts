/** The designer's server (/api): defaults for a new project, creating and opening projects. */

/** version: the framework version this designer belongs to, e.g. 1.2 or main (a0bc4cd). */
export interface Defaults { folder: string; frameworkPath: string | null; git: string | null; version: string | null }

/** A version of the framework: a branch of its repository (release/1.0 is 1.0); experimental ones are main and the others. */
export interface FrameworkVersion { name: string; branch: string; experimental: boolean }

/** path null: from its package. */
export interface ReferenceSummary { id: string | null; name: string; version: string | null; path: string | null; git: string | null; branch: string | null }
/**
 * A module the project uses: a layer of another project (which may hold several, e.g. Not: System and Security), that
 * project's version and file, where it was found, and the project that refers to it (via; null: the opened one itself).
 * id: that project's, to remove it by, if removable (referred to by the opened one itself, and not the framework).
 */
export interface ModuleSummary {
  name: string; project: string; version: string | null; path: string; source: 'Folder' | 'Git' | 'Package' | 'UserFile'; branch: string | null; via: string | null;
  id: string; removable: boolean;
}
/** references: what the project's file refers to; modules: those it uses, the lowest first; web: its web client (null: none), with the file of its icon (null: none) and whether it has an Android app; accent: the top layer's; languages: codes, the invariant one first. */
export interface ProjectSummary {
  name: string; kind: ProjectKind; version: string | null; description: string | null; path: string; accent: UiAccent; languages: string[]; references: ReferenceSummary[]; modules: ModuleSummary[];
  web: { icon: string | null; android: boolean } | null;
}
/** What the overview changes: only the values given ("": none). */
export type ProjectData = Partial<Record<'name' | 'version' | 'description', string>>;
/** accent: the top layer's colours to change, by theme ("": every theme); languages: all of them, the invariant one first. */
export type ProjectChange = ProjectData & { accent?: Record<string, string>; languages?: string[] };

/** A language a project may name: its code (de) and its English name. */
export interface Language { code: string; name: string }

/** An application is hosted; a module only gives layers to other projects. */
export type ProjectKind = 'application' | 'module';

export interface NewProject {
  kind: 'Application' | 'Module'; folder: string; name: string; namespace: string | null; database: 'Sqlite' | 'PostgreSql';
  /** Of an application: with an Android app of this ID; null: without. */
  androidAppId: string | null;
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

/** A project opened before, as the start page lists it: its name and version, its path on hover. */
export interface Recent { path: string; name: string; version: string | null; kind?: ProjectKind | null }

export const api = {
  defaults: () => call<Defaults>('GET', '/defaults'),
  /** The projects opened last, newest first: the user's, shared by every designer (also those running at the same time). */
  recent: () => call<Recent[]>('GET', '/recent'),
  remember: (project: Recent) => call<Recent[]>('POST', '/recent', project),
  forget: (path: string) => call<Recent[]>('DELETE', `/recent?path=${encodeURIComponent(path)}`),
  versions: (git: string, experimental: boolean) =>
    call<FrameworkVersion[]>('GET', `/versions?git=${encodeURIComponent(git)}&experimental=${experimental}`),
  open: (path: string) => call<ProjectSummary>('GET', `/project?path=${encodeURIComponent(path)}`),
  change: (path: string, change: ProjectChange) => call<ProjectSummary>('PUT', '/project', { path, ...change }),
  /** Where the application's icon is shown from; file: its name, so another icon has another address. */
  iconUrl: (path: string, file: string) => `/api/icon?path=${encodeURIComponent(path)}&file=${encodeURIComponent(file)}`,
  /** Gives the application another icon: PNG images of 192 and 512 pixels, in base64. */
  setIcon: (path: string, small: string, large: string) => call<{ project: ProjectSummary; log: string[] }>('PUT', '/icon', { path, small, large }),
  /** Packs the client into an Android app, too: its project, and what the client and the server need for it. */
  addAndroid: (path: string, appId: string) => call<{ project: ProjectSummary; log: string[] }>('POST', '/android', { path, appId }),
  removeAndroid: (path: string) => call<{ project: ProjectSummary; log: string[] }>('DELETE', `/android?path=${encodeURIComponent(path)}`),
  languages: () => call<Language[]>('GET', '/languages'),
  create: (project: NewProject) => call<{ project: ProjectSummary; log: string[] }>('POST', '/project', project),
  /**
   * Hears of changes of the project's files (by an editor, an AI agent, git or another designer): onChange with the
   * files changed. Gives the function that stops listening.
   */
  watch: (path: string, onChange: (files: string[]) => void) => {
    const source = new EventSource(`/api/watch?path=${encodeURIComponent(path)}`);
    source.addEventListener('changed', e => onChange((e as MessageEvent<string>).data.split('\n')));
    return () => source.close();
  },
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
  /** Takes a project out again, with all its modules; a problem, and nothing changed, if the model still needs it. */
  remove: (path: string, id: string) => call<{ project: ProjectSummary; log: string[] }>('DELETE', `/modules?path=${enc(path)}&id=${enc(id)}`),
};

// ── The model (classes, properties and the sheets they are drawn on) ─────────

export interface PropertyDefinition {
  id: number; name: string; type: string; required: boolean;
  maxLength: number | null; precision: number | null; scale: number | null;
}
/** A class as its model file has it: what the designer edits. */
export interface ClassDefinition {
  cid: number; name: string; namespace: string | null; base: string | null; mapping: string | null; table: string | null;
  interfaces: string[]; properties: PropertyDefinition[];
}
/** A property of the merged model; interface: the interface it comes from, else null. */
export interface ModelProperty { layer: string; interface: string | null; definition: PropertyDefinition }
export interface ModelClass {
  layer: string; name: string; namespace: string; fullName: string; base: string | null; interfaces: string[]; properties: ModelProperty[];
}
/** A reference every implementing class gets, e.g. Tenant of ITenantObject; class: as the interface's layer names it. */
export interface InterfaceReference { id: number; name: string; class: string; required: boolean }
export interface InterfaceDefinition {
  cid: number; name: string; namespace: string | null; external: boolean; properties: PropertyDefinition[]; references: InterfaceReference[];
}
/** referenceTargets: the full name of the class each reference points to. */
export interface ModelInterface {
  layer: string; name: string; namespace: string; fullName: string; definition: InterfaceDefinition; referenceTargets: Record<string, string>;
}
/** What a workflow's dialog edits, no entity. Its properties and references have no ids in the file; the designer numbers them itself. */
export interface ViewModelDefinition {
  cid: number; name: string; namespace: string | null; properties: PropertyDefinition[]; references: InterfaceReference[]; constructors: ConstructorDefinition[];
}
/** values: by property or reference, the C# expression it starts with. */
export interface ConstructorDefinition { id: number; parameters: ParameterDefinition[]; values: Record<string, string> }
/** A value (type) or an entity (class, as the view model's layer names it). */
export interface ParameterDefinition { id: number; name: string; type: string | null; class: string | null }
export interface ModelViewModel {
  layer: string; name: string; namespace: string; fullName: string; definition: ViewModelDefinition; referenceTargets: Record<string, string>;
}
export type Multiplicity = 'ZeroOrOne' | 'One' | 'Many';
/** multiplicity: how many of the other side the property holds; property "" on the target of an interface's reference. */
export interface AssociationEnd { class: string; property: string; multiplicity: Multiplicity }
export interface ModelAssociation { layer: string; id: number; source: AssociationEnd; target: AssociationEnd }
/** As the model file has it: multiplicity "0..1", "1" or "*". */
export interface AssociationEndDefinition { class: string; property: string; multiplicity: string }
export interface AssociationDefinition { id: number; source: AssociationEndDefinition; target: AssociationEndDefinition }

/** Where something is on a sheet, and its size; without one: the default width, as high as its content (which height never cuts off). */
export interface SheetPlace { x: number; y: number; width?: number | null; height?: number | null }
/** Where a line meets a box: at, from the top on the left and right, from the left on the top and bottom. */
export interface SheetEnd { side: 'Left' | 'Right' | 'Top' | 'Bottom'; at: number }
/** The ends of an association that were moved; the others are placed by the designer. */
export interface SheetAssociation { source: SheetEnd | null; target: SheetEnd | null }
/** A text on a sheet, for its readers only. */
export interface SheetComment extends SheetPlace { text: string }
/** classes: by name, plain for those of the package, else full; associations: by id, plain for those of the sheet's layer, else after the layer's name. */
export interface Sheet { name: string; classes: Record<string, SheetPlace>; associations: Record<string, SheetAssociation>; comments: SheetComment[] }
export interface Sheets { packages: Record<string, { sheets: Sheet[] }> }

/** version: of the files a save changes; sheets: by layer. */
export interface ModelView {
  version: string; types: string[];
  layers: { name: string; namespace: string; own: boolean }[];
  classes: ModelClass[];
  interfaces: ModelInterface[];
  viewModels: ModelViewModel[];
  associations: ModelAssociation[];
  /** What the editable layers (the project's own and those of project references) declare, as their files have it. */
  own: Record<string, OwnLayer>;
  sheets: Record<string, Sheets>;
}
/** What a layer adds to a class of a layer below (class: as the layer names it), without an interface or a derived class. */
export interface ExtensionDefinition { class: string; interfaces: string[]; properties: PropertyDefinition[] }
export interface OwnLayer { classes: ClassDefinition[]; interfaces: InterfaceDefinition[]; associations: AssociationDefinition[]; extensions: ExtensionDefinition[]; viewModels: ViewModelDefinition[] }

export const model = {
  load: (path: string) => call<ModelView>('GET', `/model?path=${encodeURIComponent(path)}`),
  /** Saves what layers declare (as it shall be) and their sheets, all or nothing; the server checks the model first. */
  save: (path: string, version: string, layers: (OwnLayer & { layer: string; sheets: Sheets })[]) =>
    call<{ model: ModelView; written: string[] }>('POST', '/model', { path, version, layers }),
};

// ── The UI (how entities are shown), as the layer's UI file writes it ───────

/** A JSON value of a YAML file: what a UI file holds, in its own keys (style, features, lists, edit-condition, ...). */
export type Yaml = string | number | boolean | null | Yaml[] | { [key: string]: Yaml };
export type YamlObject = { [key: string]: Yaml };

/** A property, reference, collection or custom feature; type: of a property, or the class referred to. */
export interface UiMember { name: string; kind: 'property' | 'reference' | 'collection' | 'custom'; type: string | null }

/** below: the UI without the edited file; own: what the file sets for the entity (null: nothing). layer null: a platform type. canBeKnown: it may have known objects. */
/** constructors: of a view model, the parameters of each that has some. */
/** origins: per unit (style, texts, features/Name, lists/all, ...) the highest layer below whose UI file sets it. */
export interface UiEntity { fullName: string; layer: string | null; members: UiMember[]; below: YamlObject; own: YamlObject | null; origins: Record<string, string>; viewModel: boolean; canBeKnown: boolean; constructors: Omit<ParameterDefinition, 'id'>[][] }

/** file: the edited UI file (null until there is one); languages: "" is the fallback. */
/** app: where the project's app runs while developing (it reads its UI again when the files change). */
/** kind: which of the layer's files: ui, workflows, rules, events or knowns (known objects). */
export type UiKind = 'ui' | 'workflows' | 'rules' | 'events' | 'knowns';
/** layers: those whose files can be edited, the lowest first. */
export interface UiView {
  version: string; layer: string; file: string | null; languages: string[]; entities: UiEntity[]; app: string | null; layers: string[]; kind: UiKind;
}
/** A colour, or a map from theme to colour ("": every theme not named): what the file sets, what the lower layers do, the highest of them that does. */
export interface UiAccent { own: Yaml; below: Yaml; origin: string | null }

export const ui = {
  /** layer null: the project's top one. */
  load: (path: string, kind: UiKind = 'ui', layer: string | null = null) =>
    call<UiView>('GET', `/ui?path=${encodeURIComponent(path)}&kind=${kind}${layer ? `&layer=${encodeURIComponent(layer)}` : ''}`),
  /** Saves the entities whose part of the file changes, as it shall be (null: the file sets nothing for it). */
  save: (path: string, version: string, layer: string, entities: Record<string, YamlObject | null>, kind: UiKind = 'ui') =>
    call<{ ui: UiView; written: string[] }>('POST', '/ui', { path, version, layer, entities, kind }),
};

// ── Update scripts ────────────────────────────────────────────────────────────

/** A change a next update script makes; dataLoss: it may lose data (a dropped column, a narrower type). */
export interface SchemaChange { table: string; text: string; dataLoss: boolean }
/** The script written; file null: the scripts cover the model, so none was needed. */
export interface WrittenScript { file: string | null; changes: SchemaChange[] }

export const schema = {
  /**
   * Writes the next script if the saved model has changes no script covers (the project's web app is built for that,
   * which takes a while). asked: by the user, so a project without such an app is a problem, not just nothing to do.
   */
  update: (path: string, asked: boolean) => call<WrittenScript>('POST', '/schema', { path, asked }),
};
