// A colour as a hex text with a picker next to it. The designer uses this file too, so it needs Mantine only.
import { useEffect, useState, type ReactNode } from 'react';
import { ActionIcon, ColorPicker, ColorSwatch, Group, Popover, TextInput } from '@mantine/core';

/** A colour as #rrggbb, from what people type (#1ba, 12b886); undefined: no hex colour. */
export function toHex(text: string): string | undefined {
  const digits = /^#?([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(text.trim())?.[1].toLowerCase();
  if (!digits) return undefined;
  return `#${digits.length === 3 ? [...digits].map(d => d + d).join('') : digits}`;
}

const SWATCHES = ['#fa5252', '#e64980', '#be4bdb', '#7950f2', '#4c6ef5', '#228be6', '#15aabf', '#12b886', '#40c057', '#82c91e', '#fab005', '#fd7e14', '#868e96', '#212529'];

/** The button that shows a colour and opens the picker for it, which gives the colour once the pointer lets go. color: any CSS colour; undefined: none is set. */
export function ColorButton({ color, onChange, label, size = 36, disabled }: {
  color: string | undefined; onChange: (hex: string) => void; label: string; size?: number; disabled?: boolean;
}) {
  const [dragged, setDragged] = useState<string | null>(null);
  useEffect(() => setDragged(null), [color]);
  const shown = dragged ?? color;
  return (
    <Popover position="bottom-end" shadow="md" withArrow trapFocus returnFocus>
      <Popover.Target>
        <ActionIcon variant="default" size={size} aria-label={label} title={label} disabled={disabled}>
          <ColorSwatch component="span" size={Math.round(size * 0.55)} color={shown ?? 'transparent'} />
        </ActionIcon>
      </Popover.Target>
      <Popover.Dropdown>
        <ColorPicker format="hex" value={toHex(shown ?? '') ?? '#228be6'} onChange={setDragged}
          onChangeEnd={hex => { if (toHex(hex) !== toHex(color ?? '')) onChange(hex); }}
          swatches={SWATCHES} swatchesPerRow={7} />
      </Popover.Dropdown>
    </Popover>
  );
}

export interface ColorFieldProps {
  /** The colour as #rrggbb; "": none. */
  value: string;
  /** Gets only colours ("" for none), not what is half typed. */
  onChange: (hex: string) => void;
  id?: string;
  label?: ReactNode;
  description?: ReactNode;
  error?: ReactNode;
  placeholder?: string;
  required?: boolean;
  readOnly?: boolean;
  size?: 'xs' | 'sm';
  /** The colour the button shows, if it is not the value's: what counts when there is none, or the colour a name stands for. */
  shown?: string;
  /** What the picker is called for screen readers. */
  pickerLabel?: string;
}

/** A text field for a hex colour and a button that opens a colour picker. */
export function ColorField({ value, onChange, shown, pickerLabel = 'Pick a colour', size = 'sm', readOnly, ...input }: ColorFieldProps) {
  const [text, setText] = useState(value);
  useEffect(() => setText(value), [value]);
  const typed = (next: string) => {
    setText(next);
    // Six digits are a whole colour; three may be on the way to six, so they wait until the field is left.
    const hex = toHex(next);
    if (next.trim() === '') onChange('');
    else if (hex && next.replace('#', '').trim().length === 6) onChange(hex);
  };
  const leave = () => {
    const hex = toHex(text);
    setText(hex ?? value);
    if (hex && hex !== value) onChange(hex);
  };
  return (
    <TextInput {...input} size={size} value={text} readOnly={readOnly} spellCheck={false} autoComplete="off"
      onChange={e => typed(e.currentTarget.value)} onBlur={leave} onKeyDown={e => { if (e.key === 'Enter') leave(); }}
      inputContainer={children => (
        <Group gap={6} wrap="nowrap" align="flex-start">
          <div style={{ flex: 1, minWidth: 0 }}>{children}</div>
          <ColorButton color={shown ?? (value || undefined)} onChange={onChange} label={pickerLabel} size={size === 'xs' ? 30 : 36} disabled={readOnly} />
        </Group>
      )} />
  );
}
