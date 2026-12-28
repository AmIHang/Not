// A text in several languages, edited one at a time. The designer uses this file too, so it needs Mantine only.
import { useId, useState, type ChangeEvent, type ReactNode } from 'react';
import { Group, Input, SegmentedControl, Textarea, TextInput, VisuallyHidden } from '@mantine/core';
import './TranslationsField.less';

export interface TranslationsFieldProps {
  /** The languages to choose from; code "" is the default text, which every other language falls back to. */
  languages: { code: string; title: string }[];
  /** The text in every language, by code. */
  values: Record<string, string>;
  onChange: (values: Record<string, string>) => void;
  onBlur?: () => void;
  /** The language edited first; the default text if it is not one of the languages. */
  language?: string;
  /** What counts for a language without a text of its own in values, by code. */
  inherited?: Record<string, string>;
  label?: string;
  /** Shown beside the label. */
  badge?: ReactNode;
  /** What the field is called for screen readers where it has no label. */
  'aria-label'?: string;
  description?: ReactNode;
  error?: ReactNode;
  maxLength?: number;
  required?: boolean;
  readOnly?: boolean;
  multiline?: boolean;
  size?: 'xs' | 'sm';
  /** Another control in place of the text field, for the language chosen (the designer's colours by theme). */
  children?: (input: { id: string; code: string; value: string; onChange: (value: string) => void }) => ReactNode;
}

/**
 * A localized text in several languages: tabs next to the title choose the language edited. A dot marks a language not
 * translated yet; its field shows the default text, which it falls back to, as placeholder. Required means the default text.
 */
export function TranslationsField({
  languages, values, onChange, language = '', inherited = {}, label, badge, 'aria-label': ariaLabel, required, multiline, children, ...props
}: TranslationsFieldProps) {
  const id = useId();
  const [code, setCode] = useState(() => (languages.some(l => l.code === language) ? language : ''));
  const change = (value: string) => onChange({ ...values, [code]: value });
  const input = {
    ...props,
    id,
    'aria-label': ariaLabel,
    value: values[code] ?? '',
    placeholder: inherited[code] || (code === '' ? undefined : values[''] || inherited['']) || undefined,
    onChange: (e: ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => change(e.currentTarget.value),
  };
  const tabs = languages.map(l => ({
    value: l.code,
    label: (
      <span className="not-translations__tab">
        {l.title}
        {!values[l.code] && !inherited[l.code] && <><span className="not-translations__missing" aria-hidden="true" /><VisuallyHidden>(—)</VisuallyHidden></>}
      </span>
    ),
  }));
  return (
    <div>
      <Group justify={label ? 'space-between' : 'flex-end'} gap="xs" wrap="nowrap" mb={4}>
        {label && <Group gap={6} wrap="nowrap"><Input.Label htmlFor={id} required={required} size={props.size}>{label}</Input.Label>{badge}</Group>}
        <SegmentedControl size="xs" value={code} onChange={setCode} data={tabs} aria-label={label ?? ariaLabel} />
      </Group>
      {children ? children({ id, code, value: values[code] ?? '', onChange: change })
        : multiline ? <Textarea {...input} autosize minRows={2} /> : <TextInput {...input} />}
    </div>
  );
}
