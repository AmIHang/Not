// Adding to a list: always a button above it, which asks for what is needed first (a name, a choice, or its own fields).
// It says only Add, the list says what; label is its name for screen readers.
import { useState, type ReactNode } from 'react';
import { Button, Combobox, Group, Popover, TextInput, useCombobox } from '@mantine/core';
import { identifier } from './modelState';

const look = { size: 'compact-xs', variant: 'light', style: { flexShrink: 0 } } as const;

/** Opens a form below the button; a choice in it needs comboboxProps={{ withinPortal: false }}, else picking closes the form. */
export function AddForm({ label, width = 260, children }: { label: string; width?: number; children: (close: () => void) => ReactNode }) {
  const [opened, setOpened] = useState(false);
  return (
    <Popover opened={opened} onChange={setOpened} width={width} position="bottom-start" withinPortal trapFocus shadow="md">
      <Popover.Target><Button {...look} aria-label={label} onClick={() => setOpened(o => !o)}>Add</Button></Popover.Target>
      <Popover.Dropdown p="xs">{children(() => setOpened(false))}</Popover.Dropdown>
    </Popover>
  );
}

/** Asks for the new one's name: an identifier (any: whatever text) that is not taken, or wildcard, which is never taken. */
export function AddNamed({ label, placeholder = 'Name', taken, any, wildcard, onAdd }: {
  label: string; placeholder?: string; taken: string[]; any?: boolean; wildcard?: string; onAdd: (name: string) => void;
}) {
  return <AddForm label={label}>{close => <NameForm {...{ placeholder, taken, any, wildcard }} onAdd={name => { onAdd(name); close(); }} />}</AddForm>;
}

function NameForm({ placeholder, taken, any, wildcard, onAdd }: { placeholder: string; taken: string[]; any?: boolean; wildcard?: string; onAdd: (name: string) => void }) {
  const [text, setText] = useState('');
  const name = text.trim();
  const error = !name || name === wildcard ? null : !any && !identifier.test(name) ? 'Not a name' : taken.includes(name) ? 'Taken' : null;
  return (
    <form onSubmit={e => { e.preventDefault(); if (name && !error) onAdd(name); }}>
      <Group gap="xs" wrap="nowrap" align="flex-start">
        <TextInput size="xs" style={{ flex: 1 }} placeholder={placeholder} aria-label={placeholder} value={text} error={error}
          onChange={e => setText(e.currentTarget.value)} data-autofocus />
        <Button size="xs" type="submit" disabled={!name || !!error}>Add</Button>
      </Group>
    </form>
  );
}

/** Lets choose what to add, by a search (it lists the first 100 found); it is added at once. */
export function AddChoice({ label, size = look.size, data, onAdd }: {
  label: string; size?: string; data: (string | { value: string; label: string })[]; onAdd: (value: string) => void;
}) {
  const [search, setSearch] = useState('');
  const box = useCombobox({
    onDropdownOpen: () => box.focusSearchInput(),
    onDropdownClose: () => { box.resetSelectedOption(); setSearch(''); box.focusTarget(); },
  });
  const q = search.trim().toLowerCase();
  const found = data.map(d => (typeof d === 'string' ? { value: d, label: d } : d)).filter(d => d.label.toLowerCase().includes(q)).slice(0, 100);
  return (
    <Combobox store={box} width={260} position="bottom-start" shadow="md" onOptionSubmit={v => { onAdd(v); box.closeDropdown(); }}>
      <Combobox.Target withAriaAttributes={false}><Button {...look} size={size} aria-label={label} onClick={() => box.toggleDropdown()}>Add</Button></Combobox.Target>
      <Combobox.Dropdown>
        <Combobox.Search value={search} onChange={e => { setSearch(e.currentTarget.value); box.updateSelectedOptionIndex(); }} placeholder="Search" aria-label={label} />
        <Combobox.Options mah={240} style={{ overflowY: 'auto' }}>
          {found.map(d => <Combobox.Option key={d.value} value={d.value} fz="xs">{d.label}</Combobox.Option>)}
          {found.length === 0 && <Combobox.Empty>{data.length === 0 ? 'Nothing left to add' : 'Nothing matches'}</Combobox.Empty>}
        </Combobox.Options>
      </Combobox.Dropdown>
    </Combobox>
  );
}
