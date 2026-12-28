// The UI as the designer edits it: what the layer's UI file sets per entity ("own"), over what it starts from ("below").
import type { Yaml, YamlObject } from './api';

export const isObject = (v: Yaml | undefined): v is YamlObject => typeof v === 'object' && v !== null && !Array.isArray(v);

/** The value at a path, e.g. ['features', 'Name', 'style', 'width']. */
export function get(value: Yaml | undefined, path: string[]): Yaml | undefined {
  let at = value;
  for (const key of path) {
    if (!isObject(at)) return undefined;
    at = at[key];
  }
  return at;
}

/** Sets the value at a path (undefined: removes it, and the mappings left empty on the way). */
export function set(value: YamlObject, path: string[], to: Yaml | undefined) {
  const [key, ...rest] = path;
  if (rest.length === 0) {
    if (to === undefined) delete value[key];
    else value[key] = to;
    return;
  }
  if (to === undefined && !isObject(value[key])) return;
  if (!isObject(value[key])) value[key] = {};
  const child = value[key] as YamlObject;
  set(child, rest, to);
  if (Object.keys(child).length === 0) delete value[key];
}

/** What the entity shows at a path: what the file sets, else what it starts from; here: whether the file sets it. */
export function effective(own: YamlObject | null, below: YamlObject, path: string[]) {
  const mine = get(own ?? undefined, path);
  return { value: mine ?? get(below, path), here: mine !== undefined, below: get(below, path) };
}

/** The text of a culture in a text value; a plain text is the fallback (""). */
export function textOf(value: Yaml | undefined, culture: string): string | undefined {
  if (typeof value === 'string') return culture === '' ? value : undefined;
  const text = isObject(value) ? value[culture] : undefined;
  return typeof text === 'string' ? text : undefined;
}

/** A text value with one culture set (or removed for ""); a text of the fallback only stays plain. */
export function withText(value: Yaml | undefined, culture: string, text: string): Yaml | undefined {
  const texts: YamlObject = typeof value === 'string' ? { '': value } : isObject(value) ? { ...value } : {};
  if (text === '') delete texts[culture];
  else texts[culture] = text;
  const keys = Object.keys(texts);
  return keys.length === 0 ? undefined : keys.length === 1 && keys[0] === '' ? texts[''] : texts;
}

/** A column of a list: its feature, and its style if the file gives it one. */
export function columnOf(column: Yaml): { name: string; style: YamlObject | undefined } {
  return typeof column === 'string' ? { name: column, style: undefined }
    : { name: String(get(column, ['name']) ?? ''), style: isObject(get(column, ['style'])) ? (get(column, ['style']) as YamlObject) : undefined };
}

/** A column as the file writes it: a plain name, or { name, style } if it has a style. */
export function column(name: string, style: YamlObject | undefined): Yaml {
  return style && Object.keys(style).length > 0 ? { name, style } : name;
}

export const ACCENTS = ['blue', 'cyan', 'teal', 'green', 'lime', 'yellow', 'orange', 'red', 'pink', 'grape', 'violet', 'indigo', 'gray', 'dark'];
/** The client's accent when no layer sets one. */
export const DEFAULT_ACCENT = 'blue';
/** An accent (a hex colour, or a name of the palette) as CSS shows it; a name only the application's client knows: transparent. */
export const cssColor = (accent: string) => (accent.startsWith('#') ? accent : `var(--mantine-color-${accent}-6, transparent)`);
export const CONTROLS = ['text', 'multiline', 'number', 'checkbox', 'date', 'color', 'select', 'dropdown', 'label', 'lookup', 'TextBox', 'Label', 'DatePicker', 'ColorPicker'];

// ── Overrides: what this layer's file sets that a lower layer's file sets too ─

/** The sections whose items are each a unit of an override; an entity's style and texts are units of their own. */
const NAMED = ['features', 'lists', 'forms', 'lookups', 'menus', 'customFeatures'];
/** The sections that are lists of entries (in files of their own): an entry is a unit, found by its identity. */
export const LISTS = ['workflows', 'rules', 'events', 'knowns'];

const text = (v: Yaml | undefined) => (typeof v === 'string' || typeof v === 'number' || typeof v === 'boolean' ? String(v) : undefined);

/** A rule's name from its kind and features, as the merger gives it; undefined for an expression rule or a group. */
function ruleName(r: YamlObject): string | undefined {
  if (Array.isArray(r.unique)) return `unique:${r.unique.map(x => String(x)).join(',')}`;
  if (text(r.required)) return `required:${text(r.required)}`;
  for (const kind of ['range', 'length', 'regex']) if (isObject(r[kind])) return `${kind}:${text(get(r[kind], ['feature'])) ?? ''}`;
  if (text(r.noCycle)) return `noCycle:${text(r.noCycle)}`;
  if (text(r.emptyOnDelete)) return `emptyOnDelete:${text(r.emptyOnDelete)}`;
  return undefined;
}

/** What makes an entry of a list the same one, as the merger matches them: a workflow by type and name, a rule, event or known object by name. */
export function identityOf(section: string, entry: YamlObject): string | undefined {
  if (section === 'workflows') return text(entry.name) ? `${text(entry.type) ?? 'Custom'}:${text(entry.name)}` : undefined;
  if (section === 'rules') return text(entry.name) ?? ruleName(entry);
  if (section === 'events') return text(entry.name) ?? (text(entry.cascadeDelete) ? `cascadeDelete:${text(entry.cascadeDelete)}` : undefined);
  if (section === 'knowns') return text(entry.name);
  return undefined;
}

/** The entries of a list section, each with its identity. */
export function entriesOf(value: Yaml | undefined, section: string): { id: string; entry: YamlObject }[] {
  const list = get(value, [section]);
  return (Array.isArray(list) ? list.filter(isObject) : []).flatMap(entry => { const id = identityOf(section, entry); return id ? [{ id, entry }] : []; });
}

/** A unit's value: a named item of a section, or an entry of a list section by its identity. */
export function unitValue(value: Yaml | undefined, unit: string): Yaml | undefined {
  const [section, ...rest] = unit.split('/');
  if (LISTS.includes(section)) return entriesOf(value, section).find(e => e.id === rest.join('/'))?.entry;
  return get(value, unit.split('/'));
}

/** Whether a rule or event entry says what to do (else it only switches the one of its name on or off). */
export function acts(section: string, entry: YamlObject) {
  if (section === 'events') return Array.isArray(entry.steps) && entry.steps.length > 0 || entry.cascadeDelete !== undefined;
  if (section === 'rules') return RULE_KINDS.some(k => entry[k] !== undefined) || entry.group !== undefined;
  return true;
}

export const RULE_KINDS = ['unique', 'required', 'range', 'length', 'regex', 'noCycle', 'emptyOnDelete', 'expression', 'fail'];
/** Units that replace what is below as a whole; the others overlay it key by key. */
const WHOLE = ['lists', 'forms'];

/** The units a file's part for an entity sets: style, texts, features/Name, lists/all, ... */
function unitsOf(own: YamlObject | null): string[] {
  if (!own) return [];
  const units = ['style', 'texts'].filter(k => isObject(own[k]) && Object.keys(own[k] as YamlObject).length > 0);
  for (const section of NAMED)
    if (isObject(own[section])) units.push(...Object.keys(own[section] as YamlObject).map(name => `${section}/${name}`));
  for (const section of LISTS) units.push(...entriesOf(own, section).map(e => `${section}/${e.id}`));
  return units;
}

/** The units of the file that a lower layer sets too (entity.origins names the highest). */
export function overridesOf(entity: { origins: Record<string, string> }, own: YamlObject | null) {
  return unitsOf(own).filter(u => entity.origins[u]);
}

/** What a unit becomes: what the file sets over what is below (lists and forms replace it whole; lookups unless they say overlay). */
export function resultOf(unit: string, below: Yaml | undefined, own: Yaml | undefined): Yaml | undefined {
  // An entry of a list: replaced by one that says what to do, else only switched on or off.
  const section = unit.split('/')[0];
  if (LISTS.includes(section)) {
    if (!isObject(own)) return below;
    return acts(section, own) || !isObject(below) ? own : { ...below, ...(own.enabled === undefined ? {} : { enabled: own.enabled }) };
  }
  const whole = WHOLE.includes(unit.split('/')[0]) || (unit.startsWith('lookups/') && !(isObject(own) && own.overlay === true));
  return whole || own === undefined ? own ?? below : merge(below, own);
}

function merge(below: Yaml | undefined, own: Yaml): Yaml {
  if (!isObject(below) || !isObject(own)) return own;
  // A key the file sets to null takes it away.
  const result: YamlObject = { ...below };
  for (const [k, v] of Object.entries(own))
    if (v === null) delete result[k];
    else result[k] = merge(below[k], v);
  return result;
}

// As the designer writes files: plain where YAML reads it as the same text (see YamlText.Scalar).
const plain = /^[A-Za-z_(]([A-Za-z0-9_./\- =<>()!?&|+*%']*[A-Za-z0-9_./\-=<>()!?&|+*%'])?$/;
const scalar = (v: Yaml): string => (typeof v === 'string' ? (plain.test(v) && !/^(true|false|null|yes|no|on|off)$/i.test(v) ? v : JSON.stringify(v)) : String(v));
const key = (k: string) => (k === '' ? '""' : scalar(k));

/** A value as YAML lines, the way the designer writes files (short parts on one line); spread: one key per line, for a diff. */
export function toYaml(value: Yaml | undefined, spread = false): string[] {
  if (value === undefined) return [];
  const flow = (v: Yaml): string => Array.isArray(v) ? `[${v.map(flow).join(', ')}]`
    : isObject(v) ? (Object.keys(v).length ? `{ ${Object.entries(v).map(([k, x]) => `${key(k)}: ${flow(x)}`).join(', ')} }` : '{}') : scalar(v);
  const depth = (v: Yaml): number => Array.isArray(v) ? 1 + Math.max(0, ...v.map(depth)) : isObject(v) ? 1 + Math.max(0, ...Object.values(v).map(depth)) : 0;
  const short = (v: Yaml) => !(Array.isArray(v) || isObject(v)) || (spread ? Array.isArray(v) && depth(v) <= 1 : depth(v) <= 2 && flow(v).length <= 70);
  const lines: string[] = [];
  const add = (v: Yaml, indent: number) => {
    const pad = ' '.repeat(indent);
    if (isObject(v))
      for (const [k, x] of Object.entries(v)) {
        if (short(x)) lines.push(`${pad}${key(k)}: ${flow(x)}`);
        else { lines.push(`${pad}${key(k)}:`); add(x, indent + 2); }
      }
    else if (Array.isArray(v))
      for (const x of v) {
        if (short(x)) lines.push(`${pad}- ${flow(x)}`);
        else { const at = lines.length; add(x, indent + 2); lines[at] = `${pad}- ${lines[at].trimStart()}`; }
      }
    else lines.push(pad + scalar(v));
  };
  if (short(value)) return [flow(value)];
  add(value, 0);
  return lines;
}

/** A line diff: each line of either side, marked as the same, gone (only left) or new (only right). */
export function diffLines(left: string[], right: string[]): { text: string; kind: 'same' | 'gone' | 'new' }[] {
  const n = left.length, m = right.length;
  const lcs = Array.from({ length: n + 1 }, () => new Array<number>(m + 1).fill(0));
  for (let i = n - 1; i >= 0; i--)
    for (let j = m - 1; j >= 0; j--)
      lcs[i][j] = left[i] === right[j] ? lcs[i + 1][j + 1] + 1 : Math.max(lcs[i + 1][j], lcs[i][j + 1]);
  const result: { text: string; kind: 'same' | 'gone' | 'new' }[] = [];
  let i = 0, j = 0;
  while (i < n || j < m)
    if (i < n && j < m && left[i] === right[j]) { result.push({ text: left[i], kind: 'same' }); i++; j++; }
    else if (j < m && (i === n || lcs[i][j + 1] >= lcs[i + 1][j])) { result.push({ text: right[j], kind: 'new' }); j++; }
    else { result.push({ text: left[i], kind: 'gone' }); i++; }
  return result;
}
