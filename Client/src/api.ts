// The UI endpoints of the server (NotUi): what they return and how to call them.

export type Style = Record<string, unknown>;

/** A property or reference as the server describes it: where it is shown and how it is edited. */
export interface Field {
  name: string;
  title: string;
  style: Style;
  type: 'string' | 'integer' | 'number' | 'boolean' | 'dateTime' | 'guid' | 'reference';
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
}

export interface Reference {
  entity: string;
  oid: number;
  text: string;
}

export type Value = string | number | boolean | Reference | null;

export interface Row {
  entity: string;
  oid: number;
  text: string;
  values: Record<string, Value>;
}

export interface ListView {
  entity: string;
  list: string;
  lookup: string;
  title: string;
  sortable: boolean;
  searchable: boolean;
  filters: Field[];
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
  | {
      kind: 'command';
      name: string;
      title: string;
      icon: string | null;
      shortcut: string | null;
      priority: number;
      style: Style;
      workflowType: 'View' | 'Add';
      workflowEntity: string;
      open: { list: string; name: string; lookup: string } | { form: string; name: string; oid: 'new' };
    };

export interface MenuView {
  name: string;
  entity: string;
  style: Style;
  items: MenuItem[];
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

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  const response = await fetch(`/ui${path}`, {
    method,
    headers: { 'Accept-Language': language, ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (response.status === 204) return undefined as T;
  const json = await response.json().catch(() => null);
  if (response.status === 400 && json?.errors) throw new ValidationError(json.errors);
  if (!response.ok) throw new Error(json?.detail ?? json?.title ?? `${response.status} ${response.statusText}`);
  return json as T;
}

const query = (params: Record<string, string | number | undefined | null>) => {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params))
    if (value !== undefined && value !== null && value !== '') search.set(key, String(value));
  const text = search.toString();
  return text ? `?${text}` : '';
};

const at = (entity: string) => encodeURIComponent(entity);

export const api = {
  menu: (name: string, entity?: string) => call<MenuView>('GET', `/menu/${encodeURIComponent(name)}${query({ entity })}`),

  list: (entity: string, p: { list?: string; lookup?: string; skip?: number; take?: number; q?: string; orderBy?: string; filters?: Record<string, string> }) =>
    call<ListView>('GET', `/list/${at(entity)}${query({ list: p.list, lookup: p.lookup, skip: p.skip, take: p.take, q: p.q, orderBy: p.orderBy, ...prefix(p.filters) })}`),

  form: (entity: string, oid: number | 'new', form?: string) => call<FormView>('GET', `/form/${at(entity)}/${oid}${query({ form })}`),

  save: (entity: string, oid: number | 'new', values: Record<string, unknown>, form?: string) =>
    call<FormView>('POST', `/form/${at(entity)}/${oid}${query({ form })}`, values),

  /** The form as it would be with the values set; nothing is saved. */
  evaluate: (entity: string, oid: number | 'new', values: Record<string, unknown>, form?: string) =>
    call<FormView>('POST', `/form/${at(entity)}/${oid}/evaluate${query({ form })}`, values),

  remove: (entity: string, oid: number) => call<void>('DELETE', `/form/${at(entity)}/${oid}`),

  /** Choices for a feature of an entity, or (with lookup) for a filter feature of that lookup. */
  choices: (entity: string, feature: string, p: { lookup?: string; oid?: number; q?: string; take?: number }) =>
    call<Choices>('GET', `/lookup/${at(entity)}/${encodeURIComponent(feature)}${query(p)}`),
};

function prefix(filters?: Record<string, string>) {
  return Object.fromEntries(Object.entries(filters ?? {}).map(([k, v]) => [`f.${k}`, v]));
}
