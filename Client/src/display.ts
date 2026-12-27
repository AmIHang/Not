import dayjs from 'dayjs';
import localizedFormat from 'dayjs/plugin/localizedFormat';
import 'dayjs/locale/de';

dayjs.extend(localizedFormat);
import { getLanguage, isReference, type Field, type Translations, type Value } from './api';

/** A localized text in the UI language, else the default (code ""). */
export const translated = (t: Translations) => t[getLanguage()] || t[''] || '';

/** A value as text, e.g. in a list cell: references show their text, dates follow the feature's dateMode. */
export function display(value: Value | undefined, field: Field): string {
  if (value === null || value === undefined) return '';
  if (typeof value === 'object') return isReference(value) ? value.text : translated(value);
  if (typeof value === 'boolean') return value ? '✓' : '✗';
  if (field.type === 'dateTime' && typeof value === 'string') {
    const mode = field.style.dateMode ?? 'dateTime';
    return dayjs(value).format(mode === 'date' ? 'L' : mode === 'time' ? 'LT' : 'L LT');
  }
  return String(value);
}

/** A value as a list filter sends it (f.Name=...): references by OID. */
export function filterText(value: Value): string | undefined {
  if (value === null || value === undefined || value === '') return undefined;
  if (isReference(value)) return String(value.oid);
  return String(value);
}
