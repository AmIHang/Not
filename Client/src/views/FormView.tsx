import { useEffect, useState, type ReactNode } from 'react';
import { Alert, Button, Fieldset, Group, Paper, SimpleGrid, Stack, Tabs, Text, Title } from '@mantine/core';
import { api, ValidationError, type FormItem, type FormPart, type FormView as Form, type Value } from '../api';
import { resolveControl } from '../registry';
import { navigate } from '../route';

/** A form of an object ("new" for a new one): the server's items in order, saved with the server's checks. */
export function FormView({ entity, oid, form }: { entity: string; oid: number | 'new'; form?: string }) {
  const [data, setData] = useState<Form | null>(null);
  const [changes, setChanges] = useState<Record<string, Value>>({});
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [problem, setProblem] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    let cancelled = false;
    setChanges({}); setErrors({}); setProblem(null);
    api.form(entity, oid, form).then(f => !cancelled && setData(f)).catch(e => !cancelled && setProblem(e.message));
    return () => { cancelled = true; };
  }, [entity, oid, form]);

  if (!data) return problem ? <Alert color="red">{problem}</Alert> : null;

  const save = async () => {
    setSaving(true); setProblem(null);
    try {
      // References go to the server as their OID.
      const values = Object.fromEntries(Object.entries(changes).map(([k, v]) => [k, v !== null && typeof v === 'object' ? v.oid : v]));
      const saved = await api.save(entity, oid, values, form);
      setChanges({}); setErrors({});
      if (oid === 'new') navigate({ view: 'form', entity: saved.entity, oid: saved.oid!, form });
      else setData(saved);
    } catch (e) {
      if (e instanceof ValidationError) setErrors(Object.fromEntries(Object.entries(e.errors).map(([k, v]) => [k, v.join(' ')])));
      else setProblem((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const remove = async () => {
    try {
      await api.remove(entity, data.oid!);
      navigate({ view: 'list', entity: data.entity });
    } catch (e) {
      setProblem((e as Error).message);
    }
  };

  const context: Context = {
    entity: data.entity,
    readOnly: false,
    value: (name, initial) => (name in changes ? changes[name] : initial),
    change: (name, value) => { setChanges(c => ({ ...c, [name]: value })); setErrors(e => ({ ...e, [name]: '' })); },
    errors,
  };

  return (
    <div className="not-form">
      <Group justify="space-between" mb="md">
        <div>
          <Title order={3}>{data.title}</Title>
          {data.text && <Text c="dimmed">{data.text}</Text>}
        </div>
        <Group>
          {data.oid !== null && <Button variant="subtle" color="red" onClick={remove}>✕</Button>}
          <Button onClick={save} loading={saving} disabled={Object.keys(changes).length === 0}>✓</Button>
        </Group>
      </Group>
      {problem && <Alert color="red" mb="md">{problem}</Alert>}
      <Stack>{renderItems(data.items, context)}</Stack>
    </div>
  );
}

interface Context {
  entity: string;
  readOnly: boolean;
  value: (name: string, initial: Value) => Value;
  change: (name: string, value: Value) => void;
  errors: Record<string, string>;
}

/** Items in order; tiles next to each other are shown side by side. */
function renderItems(items: FormItem[], context: Context): ReactNode[] {
  const result: ReactNode[] = [];
  for (let i = 0; i < items.length; i++) {
    const item = items[i];
    if (item.kind !== 'tile') {
      result.push(renderItem(item, context, i));
      continue;
    }
    const tiles: FormPart[] = [];
    for (; i < items.length && items[i].kind === 'tile'; i++) tiles.push(items[i] as FormPart);
    i--;
    result.push(
      <SimpleGrid key={`tiles-${i}`} cols={{ base: 1, md: Math.min(tiles.length, 4) }}>
        {tiles.map((tile, t) => (
          <Paper key={t} withBorder p="sm" className="not-tile">
            {tile.title && <Text fw={600} mb="xs">{tile.title}</Text>}
            <Stack>{renderItems(tile.items, partContext(tile, context))}</Stack>
          </Paper>
        ))}
      </SimpleGrid>,
    );
  }
  return result;
}

function renderItem(item: FormItem, context: Context, key: number): ReactNode {
  if (item.kind === 'feature') {
    const Control = resolveControl(item);
    const placement = item.style['title-placement'];
    const control = (
      <Control field={item} mode="form" owner={{ entity: context.entity }} readOnly={item.readOnly || context.readOnly}
        label={placement === 'left' || placement === 'none' ? undefined : item.title}
        value={context.value(item.name, item.value)} onChange={v => context.change(item.name, v)}
        error={context.errors[item.name] || undefined} />
    );
    return placement === 'left'
      ? <div key={key} className="not-field not-field--left"><label className="not-field__label">{item.title}</label>{control}</div>
      : <div key={key} className="not-field">{control}</div>;
  }
  if (item.kind === 'tabs') {
    const tabs = item.items.filter((i): i is FormPart => i.kind === 'section');
    return (
      <Tabs key={key} defaultValue="0">
        <Tabs.List>{tabs.map((tab, t) => <Tabs.Tab key={t} value={String(t)}>{tab.title || tab.name}</Tabs.Tab>)}</Tabs.List>
        {tabs.map((tab, t) => (
          <Tabs.Panel key={t} value={String(t)} pt="sm">
            <Stack>{renderItems(tab.items, partContext(tab, context))}</Stack>
          </Tabs.Panel>
        ))}
      </Tabs>
    );
  }
  // A section; one showing another form has that form's items.
  const items = renderItems(item.items, partContext(item, context));
  return item.title
    ? <Fieldset key={key} legend={item.title} className="not-section"><Stack>{items}</Stack></Fieldset>
    : <Stack key={key} className="not-section">{items}</Stack>;
}

/** A part with style readOnly: true shows its features read-only. */
function partContext(part: FormPart, context: Context): Context {
  return part.style.readOnly === true ? { ...context, readOnly: true } : context;
}
