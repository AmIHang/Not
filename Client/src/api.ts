// The UI endpoints of the server (NotUi): what they return and how to call them.

export type Style = Record<string, unknown>;

/** A property or reference as the server describes it: where it is shown and how it is edited. */
export interface Field {
  name: string;
  title: string;
  style: Style;
  type: 'string' | 'integer' | 'number' | 'boolean' | 'dateTime' | 'guid' | 'reference' | 'collection';
  gui: string;
  required: boolean;
  readOnly: boolean;
  description?: string;
  maxLength?: number;
  /** Full name of the entity a reference points to. */
  target?: string;
  /** Fixed values a value feature may take. */
  items?: string[];
  /** A custom feature: computed by the server (in the database for lists), never edited. */
  computed?: boolean;
  /** A collection in a form: the list of its target, page by page (api.collection), and what the user may do with it. */
  collection?: Collection;
  /**
   * An editable localized text in a form, kept in more than one language: its value is a Translations, and the default
   * (code "") is what every other language falls back to.
   */
  languages?: { code: string; title: string }[];
}

/** A localized text in every language, by code; "" is the default. */
export type Translations = Record<string, string>;

export interface Collection {
  list: string;
  add: boolean;
  edit: boolean;
  delete: boolean;
  addForm: string | null;
  editForm: string | null;
  texts: { new: string; deleteQuestion: string; yes: string; no: string };
}

/** The object a new object is added to, in its collection habitat. */
export interface Parent {
  entity: string;
  oid: number;
  habitat: string;
}

export interface Reference {
  entity: string;
  oid: number;
  text: string;
}

export type Value = string | number | boolean | Reference | Translations | null;

export const isReference = (v: Value | undefined): v is Reference => v !== null && typeof v === 'object' && 'oid' in v;

export interface Row {
  entity: string;
  oid: number;
  /** One more with each change someone saves; see api.save. */
  version: number;
  text: string;
  values: Record<string, Value>;
}

/** A filter feature of a list: value is what the list is filtered by. */
export interface FilterField extends Field {
  value?: Value;
  /** It filters from the start; only sending it empty (f.Name=) turns it off. */
  initial?: boolean;
}

export interface SearchTexts {
  search: string;
  filter: string;
  /** {0}: the filter's title. */
  removeFilter: string;
  clear: string;
}

export interface ListView {
  entity: string;
  list: string;
  lookup: string;
  title: string;
  sortable: boolean;
  searchable: boolean;
  filters: FilterField[];
  texts: SearchTexts;
  groupBy: string[];
  pageSize: number;
  total: number;
  style: Style;
  columns: Field[];
  rows: Row[];
}

export type FormItem = (Field & { kind: 'feature'; value: Value }) | FormPart;

export interface FormPart {
  kind: 'section' | 'tile' | 'tabs';
  name: string | null;
  ref: string | null;
  title: string;
  style: Style;
  items: FormItem[];
}

export interface FormView {
  entity: string;
  form: string;
  oid: number | null;
  /** The object's version (null for a new one): save and remove send it, so the server notices changes of others. */
  version: number | null;
  title: string;
  text: string | null;
  style: Style;
  entityStyle: Style;
  /** What the form shows depends on its values (conditions, custom features): ask again with evaluate when they change. */
  dynamic: boolean;
  items: FormItem[];
}

/** Objects to choose from (a reference) or fixed items (a value feature). */
export type Choices =
  | { entity: string; lookup: string; list: string; searchable: boolean; filters: Field[]; total: number; style: Style; columns: Field[]; items: Row[] }
  | { entity: string; feature: string; items: { value: string; text: string }[] };

export type MenuItem =
  | { kind: 'group'; name: string; title: string; icon: string | null; style: Style; items: MenuItem[] }
  | MenuCommand;

interface CommandBase {
  kind: 'command';
  name: string;
  title: string;
  icon: string | null;
  shortcut: string | null;
  priority: number;
  style: Style;
  workflowEntity: string;
}

export type MenuCommand =
  | (CommandBase & {
      workflowType: 'View' | 'Add';
      open: { list: string; name: string; lookup: string } | { form: string; name: string; oid: 'new' };
    })
  | (CommandBase & {
      workflowType: 'Custom';
      /** The workflow to start: for the object the menu is shown for (forObject), or for none. */
      run: { entity: string; workflow: string; forObject: boolean };
      /** Whether it can run now: a saved object that meets the workflow's condition. */
      available: boolean;
    });

/** What a running workflow asks the user; it waits on the server until the answer comes. */
export type Ask =
  | { kind: 'message'; text: string; severity: 'info' | 'warning' | 'error'; buttons: { ok: string } }
  | { kind: 'question'; text: string; buttons: { yes: string; no: string } }
  | { kind: 'selectObject'; entity: string; lookup: string; list: string | null; title: string; buttons: { ok: string; cancel: string } }
  /** A form of an entity or view model to fill in; the answer is its changed values. */
  | { kind: 'editForm'; form: FormView; buttons: { ok: string; cancel: string } };

/** Who is signed in and how one signs in; security false: the server has no sign-in. */
export interface Me {
  security: boolean;
  passwordLogin?: boolean;
  /** Sign-in providers; signing in with one leaves the page (GET /ui/auth/external/<name>). */
  providers?: { name: string; title: string }[];
  /** The accent colour the layers set, by theme ("": every theme not named); null: none does. */
  accent?: Record<string, string> | null;
  /** The languages of the project, by code: the invariant one (the default) first, then the others in its order. */
  languages?: string[];
  /** canChangePassword: the user signs in with a password and may set a new one (POST /ui/auth/password). */
  user?: { oid: number; username: string; name: string; canChangePassword?: boolean } | null;
  tenants?: { oid: number; name: string }[];
  tenant?: { oid: number; name: string } | null;
  texts?: {
    username: string; password: string; signIn: string; signOut: string; signInWith: string; externalLoginFailed: string;
    changePassword: string; currentPassword: string; newPassword: string; passwordChanged: string; save: string;
  };
}

export type WorkflowStep =
  /** step: the number of the question; the answer names it, so one sent twice does not count for the next question. */
  | { run: string; step: number; ask: Ask }
  | { done: true; saved: boolean; cancelled?: boolean; navigate?: { entity: string; oid: number; form: string | null } | null };

export interface MenuView {
  name: string;
  entity: string;
  style: Style;
  items: MenuItem[];
}

/**
 * Someone else saved the object since it was loaded (`problem.conflict` of a 409; no other 409 has it). goOn: the text of
 * the button that goes on nevertheless, with `version`. Texts are the server's.
 */
export type Conflict =
  | { reason: 'changed'; version: number; reload: string; goOn: string; close: string }
  | { reason: 'deleted'; close: string };

export const conflictOf = (e: unknown): Conflict | null =>
  e instanceof ProblemError && e.problem?.conflict ? (e.problem.conflict as Conflict) : null;

/** An error the server answered with; `problem` is its body (e.g. `ended` for a workflow that stopped). */
export class ProblemError extends Error {
  constructor(message: string, public readonly problem: Record<string, unknown> | null) {
    super(message);
  }
}

/** Errors per feature from a save the server refused. */
export class ValidationError extends Error {
  constructor(public readonly errors: Record<string, string[]>) {
    super('The form has errors.');
  }
}

let language = navigator.language.slice(0, 2);

/** The UI culture texts come in (sent as Accept-Language). */
export function setLanguage(value: string) {
  language = value;
}

export const getLanguage = () => language;

/** Keeps the refresh token between starts of an app; it must be a safe place (the device's keystore, not localStorage). */
export interface TokenStore {
  get(): Promise<string | null>;
  /** null: signed out, forget it. */
  set(refreshToken: string | null): Promise<void>;
}

/** Signs in with a provider in the system's browser, for an app: providers such as Google refuse a web view. */
export interface AppBrowser {
  /** The app's address the sign-in goes back to, one of the server's AppReturnUrls. */
  returnUrl: string;
  /** Opens the address in the system's browser and answers with the address the app was opened with then. */
  open(url: string): Promise<string>;
}

interface Tokens { accessToken: string; refreshToken: string }

let server = '';
let tokens: TokenStore | undefined;
let browser: AppBrowser | undefined;
let access: string | null = null;   // only in memory
let refreshing: Promise<boolean> | null = null;

/**
 * For an app that does not come from the server itself, before the first render. server: where it is, without a slash at
 * the end (default: the origin of the page). tokens: sign in with tokens instead of the cookie, which other origins do
 * not get. browser: with tokens, also sign in with the server's providers; without it, their buttons are not shown.
 */
export function configureApi(options: { server?: string; tokens?: TokenStore; browser?: AppBrowser }) {
  server = options.server ?? '';
  tokens = options.tokens;
  browser = options.browser;
}

const base64Url = (bytes: Uint8Array) => btoa(String.fromCharCode(...bytes)).replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '');

const send = (method: string, path: string, body?: unknown) => fetch(`${server}/ui${path}`, {
  method,
  headers: {
    'Accept-Language': language,
    ...(access ? { Authorization: `Bearer ${access}` } : {}),
    ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
  },
  body: body === undefined ? undefined : JSON.stringify(body),
});

async function keep(answer: Tokens | null) {
  access = answer?.accessToken ?? null;
  await tokens!.set(answer?.refreshToken ?? null);
}

/** Gets a new access token with the stored refresh token, once for all calls that wait for it; false: signed out. */
const refresh = () => refreshing ??= renew().finally(() => { refreshing = null; });

async function renew() {
  const refreshToken = await tokens!.get();
  if (!refreshToken) return false;
  const response = await send('POST', '/auth/refresh', { refreshToken });
  // Only the server's no signs out; without a connection the user stays signed in.
  if (!response.ok && response.status !== 401) throw new ProblemError(`${response.status} ${response.statusText}`, null);
  await keep(response.ok ? await response.json() : null);
  return response.ok;
}

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  if (tokens && !access) await refresh();
  const used = access;
  let response = await send(method, path, body);
  if (response.status === 401 && used) {
    // The access token expired: again with a new one, which another call may have got already, or signed out.
    if (access === used) await refresh();
    response = await send(method, path, body);
  }
  if (response.status === 204) return undefined as T;
  // Signed out (or the sign-in expired): the app shows its sign-in page again.
  if (response.status === 401 && !path.startsWith('/auth/')) window.dispatchEvent(new Event('not:signed-out'));
  const json = await response.json().catch(() => null);
  if (response.status === 400 && json?.errors) throw new ValidationError(json.errors);
  if (!response.ok) throw new ProblemError(json?.detail ?? json?.title ?? `${response.status} ${response.statusText}`, json);
  return json as T;
}

const query = (params: Record<string, string | number | undefined | null>, filters: Record<string, string> = {}) => {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params))
    if (value !== undefined && value !== null && value !== '') search.set(key, String(value));
  for (const [key, value] of Object.entries(filters)) search.set(`f.${key}`, value);
  const text = search.toString();
  return text ? `?${text}` : '';
};

const at = (entity: string) => encodeURIComponent(entity);

export const api = {
  /** A menu of an entity; with oid, for that object (its Custom commands say whether they are available). */
  menu: (name: string, entity?: string, oid?: number) => call<MenuView>('GET', `/menu/${encodeURIComponent(name)}${query({ entity, oid })}`),

  /** A page of a list; an empty filter ('') turns off one that filters from the start. mobile: its mobile alternative, if it has one. */
  list: (entity: string, p: { list?: string; lookup?: string; skip?: number; take?: number; q?: string; orderBy?: string; filters?: Record<string, string>; mobile?: boolean }) =>
    call<ListView>('GET', `/list/${at(entity)}${query({ list: p.list, lookup: p.lookup, skip: p.skip, take: p.take, q: p.q, orderBy: p.orderBy, ...mobileQuery(p.mobile) }, p.filters)}`),

  /**
   * A form of an object; a new one with parent goes into the parent's collection. mobile: its mobile alternative, if it
   * has one; save and evaluate then with the form the answer names.
   */
  form: (entity: string, oid: number | 'new', form?: string, parent?: Parent, mobile?: boolean) =>
    call<FormView>('GET', `/form/${at(entity)}/${oid}${query({ form, ...parentQuery(parent), ...mobileQuery(mobile) })}`),

  /**
   * acceptWarnings: the user confirmed the warnings of rules (see useWarnings). version: the one the form was loaded with;
   * if someone else saved the object since, the save fails with a conflict (see conflictOf). Without it, it overwrites.
   */
  save: (entity: string, oid: number | 'new', values: Record<string, unknown>, form?: string, parent?: Parent, acceptWarnings?: boolean, version?: number | null) =>
    call<FormView>('POST', `/form/${at(entity)}/${oid}${query({ form, ...parentQuery(parent), acceptWarnings: acceptWarnings ? 'true' : undefined, version })}`, values),

  /** The form as it would be with the values set; nothing is saved. */
  evaluate: (entity: string, oid: number | 'new', values: Record<string, unknown>, form?: string, parent?: Parent) =>
    call<FormView>('POST', `/form/${at(entity)}/${oid}/evaluate${query({ form, ...parentQuery(parent) })}`, values),

  /** A page of the objects in a collection of an object, as a list of the target. */
  collection: (entity: string, oid: number, feature: string, { mobile, ...p }: { list?: string; skip?: number; take?: number; orderBy?: string; mobile?: boolean }) =>
    call<ListView>('GET', `/form/${at(entity)}/${oid}/collection/${encodeURIComponent(feature)}${query({ ...p, ...mobileQuery(mobile) })}`),

  /** Deletes an object; from a collection, name its parent (the server checks the collection's delete-command). version: as for save. */
  remove: (entity: string, oid: number, parent?: Parent, acceptWarnings?: boolean, version?: number | null) =>
    call<void>('DELETE', `/form/${at(entity)}/${oid}${query({ ...parentQuery(parent), acceptWarnings: acceptWarnings ? 'true' : undefined, version })}`),

  /** With tokens there are providers only with a browser to sign in with: on the page, their sign-in ends in a cookie. */
  me: () => call<Me>('GET', '/auth/me').then(me => (tokens && !browser ? { ...me, providers: [] } : me)),
  login: (username: string, password: string) =>
    tokens ? renewed('/auth/token', { username, password }) : call<Me>('POST', '/auth/login', { username, password }),
  logout: async () => {
    if (!tokens) return call<Me>('POST', '/auth/logout');
    await refreshing?.catch(() => {});   // or it would store its token after this
    await keep(null);
    return api.me();
  },
  /** Where signing in with a provider starts; it comes back to `returnUrl` (a path of the server's site). */
  externalLogin: (provider: string, returnUrl: string) => `${server}/ui/auth/external/${encodeURIComponent(provider)}?returnUrl=${encodeURIComponent(returnUrl)}`,
  /** Whether signing in with a provider takes externalSignIn instead of following externalLogin. */
  signsInOutside: () => !!tokens && !!browser,
  /**
   * Signs in with a provider in the system's browser. It comes back with a code that only the secret made here turns into
   * tokens. If the user closes the browser instead, this never answers.
   */
  externalSignIn: async (provider: string) => {
    const secret = base64Url(crypto.getRandomValues(new Uint8Array(32)));
    const challenge = base64Url(new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(secret))));
    const back = await browser!.open(`${api.externalLogin(provider, browser!.returnUrl)}&challenge=${challenge}`);
    // Without a code (?signInFailed) the server refuses, too, and says why.
    return renewed('/auth/external/token', { code: new URL(back).searchParams.get('code'), secret });
  },
  /** The tenant to work in, one of me.tenants. */
  tenant: (oid: number) => (tokens ? renewed('/auth/tenant', { tenant: oid }) : call<Me>('POST', '/auth/tenant', { tenant: oid })),
  /** A new password; a wrong current one or a too short new one is a ValidationError (current, password). */
  changePassword: async (current: string, password: string) => {
    const answer = await call<Tokens | undefined>('POST', '/auth/password', { current, password });
    if (tokens) await keep(answer!);   // the new password ended the old refresh token
  },

  /** Choices for a feature of an entity, or (with lookup) for a filter feature of that lookup. */
  choices: (entity: string, feature: string, p: { lookup?: string; oid?: number; q?: string; take?: number }) =>
    call<Choices>('GET', `/lookup/${at(entity)}/${encodeURIComponent(feature)}${query(p)}`),

  /** Objects found by a lookup of an entity, shown with its list (or with list). */
  lookup: (entity: string, p: { lookup?: string; list?: string | null; q?: string; take?: number }) =>
    call<Choices>('GET', `/lookup/${at(entity)}${query(p)}`),

  /** Starts a workflow, for the object oid or for none; it runs until it asks something or ends. */
  workflow: (entity: string, name: string, oid?: number) =>
    call<WorkflowStep>('POST', `/workflow/${at(entity)}/${encodeURIComponent(name)}${query({ oid })}`),

  /**
   * Answers what a running workflow asks: true or false, the OID of the chosen object, the values of a form, or null (OK, or
   * cancel a selection or form). acceptWarnings: the user confirmed the warnings of a form's rules (see useWarnings).
   */
  answer: (run: string, step: number, answer: unknown, acceptWarnings?: boolean) =>
    call<WorkflowStep>('POST', `/workflow/run/${run}`, { step, answer, acceptWarnings }),

  /** The form a workflow shows in its dialog as it would be with the values set. */
  evaluateAnswer: (run: string, step: number, values: Record<string, unknown>) =>
    call<FormView>('POST', `/workflow/run/${run}/evaluate`, { step, values }),

  cancelWorkflow: (run: string) => call<void>('DELETE', `/workflow/run/${run}`),
};

/** Signs in or changes the sign-in: the server answers with new tokens. */
async function renewed(path: string, body: unknown): Promise<Me> {
  await keep(await call<Tokens>('POST', path, body));
  return api.me();
}

const mobileQuery = (mobile?: boolean) => ({ mobile: mobile ? 'true' : undefined });

function parentQuery(parent?: Parent) {
  return parent ? { parent: parent.entity, parentOid: parent.oid, habitat: parent.habitat } : {};
}
