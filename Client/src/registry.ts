import type { ComponentType } from 'react';
import type { Field, Value } from './api';

/** What a control gets: the feature as the server describes it, its value and where its choices come from. */
export interface ControlProps {
  field: Field;
  value: Value;
  onChange: (value: Value) => void;
  /** The title to show next to the control; undefined where the UI places no title (title-placement: none, or left). */
  label?: string;
  error?: string;
  readOnly: boolean;
  /** The entity the feature belongs to, and for a list's filter feature the lookup it belongs to. */
  owner: { entity: string; lookup?: string; oid?: number };
  /** A form field, or an input that filters a list (empty means: no filter). */
  mode: 'form' | 'filter';
}

export type Control = ComponentType<ControlProps>;

const controls = new Map<string, Control>();

/**
 * Registers a control under a name, for features whose style sets <c>control-source</c> (or whose <c>gui</c> is)
 * that name; a project registers its custom controls this way, and may replace a built-in one.
 */
export function registerControl(name: string, control: Control) {
  controls.set(name, control);
}

/** The control for a feature: its control-source, else its gui, else the default for its type. */
export function resolveControl(field: Field): Control {
  const source = field.style['control-source'];
  return (typeof source === 'string' ? controls.get(source) : undefined)
    ?? controls.get(field.gui)
    ?? controls.get(defaultControl(field))
    ?? controls.get('text')!;
}

function defaultControl(field: Field): string {
  if (field.items) return 'select';
  switch (field.type) {
    case 'reference': return 'lookup';
    case 'boolean': return 'checkbox';
    case 'dateTime': return 'date';
    case 'integer':
    case 'number': return 'number';
    default: return field.style['multi-line'] === true ? 'multiline' : 'text';
  }
}
