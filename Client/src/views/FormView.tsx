import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Alert, Button, Fieldset, Group, Paper, SimpleGrid, Stack, Tabs, Text, Title } from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, isReference, ValidationError, type FormItem, type FormPart, type FormView as Form, type MenuCommand, type Parent, type Value } from '../api';
import { CollectionView } from './CollectionView';
import { resolveControl } from '../registry';
import { useMobile, useOpenedMobile } from '../mobile';
import { navigate } from '../route';
import { flatten, runCommand } from './MenuNav';
import { useWorkflows } from './Workflow';
import { useWarnings } from './Warnings';

/** A form of an object ("new" for a new one): the server's items in order, saved with the server's checks. */
export function FormView({ entity, oid, form, parent }: { entity: string; oid: number | 'new'; form?: string; parent?: Parent }) {
  const [data, setData] = useState<Form | null>(null);
  const [changes, setChanges] = useState<Record<string, Value>>({});
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [problem, setProblem] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [pending] = useDebouncedValue(changes, 300);
  // The entity's toolbar menu, for this object; loaded again with the form, e.g. after a workflow saved something.
  const [toolbar, setToolbar] = useState<MenuCommand[]>([]);
  const [version, setVersion] = useState(0);
  const workflows = useWorkflows(done => done.saved && !done.navigate && setVersion(v => v + 1));
  const warnings = useWarnings();
  const mobile = useMobile();
  const alternative = useOpenedMobile();
  // Custom features with auto-update false keep the value they were first shown with, until the form is loaded or saved again.
  const fixed = useRef(new Map<string, Value>());
  const show = (f: Form, fresh: boolean) => {
    if (fresh) fixed.current = new Map();
    // Evaluated for the unsaved values, a form is read again, but the user still edits the version they loaded.
    setData(d => ({ ...f, version: fresh || !d ? f.version : d.version, items: keep(f.items, fixed.current) }));
  };

  useEffect(() => {
    let cancelled = false;
    setChanges({}); setErrors({}); setProblem(null);
    api.form(entity, oid, form, parent, alternative).then(f => !cancelled && show(f, true)).catch(e => !cancelled && setProblem(e.message));
    api.menu('toolbar', entity, oid === 'new' ? undefined : oid)
      .then(m => !cancelled && setToolbar(flatten(m.items)))
      .catch(() => !cancelled && setToolbar([]));   // an entity without a toolbar
    return () => { cancelled = true; };
  }, [entity, oid, form, version, alternative]);

  // A dynamic form shows what its conditions and custom features make of the unsaved values.
  useEffect(() => {
    if (!data?.dynamic || Object.keys(pending).length === 0) return;
    let cancelled = false;
    api.evaluate(entity, oid, toServer(pending), data.form, parent).then(f => !cancelled && show(f, false)).catch(() => {});
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only unsaved values trigger it
  }, [pending]);

  if (!data) return problem ? <Alert color="red">{problem}</Alert> : null;

  const save = async () => {
    setSaving(true); setProblem(null);
    try {
      const done = await warnings.run((accept, seen) => api.save(entity, oid, toServer(changes), data.form, parent, accept, seen), data.version);
      if (!done.ok) {
        if (done.reload) setVersion(v => v + 1);
        return;
      }
      const saved = done.value;
      setChanges({}); setErrors({});
      // A new object of a collection: back to the object it was added to.
      if (oid === 'new') navigate(parent ? { view: 'form', entity: parent.entity, oid: parent.oid } : { view: 'form', entity: saved.entity, oid: saved.oid!, form });
      else show(saved, true);
    } catch (e) {
      if (e instanceof ValidationError) {
        setErrors(Object.fromEntries(Object.entries(e.errors).map(([k, v]) => [k, v.join(' ')])));
        // Broken rules about the object as a whole.
        if (e.errors['']) setProblem(e.errors[''].join(' '));
      }
      else setProblem((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const remove = async () => {
    try {
      const done = await warnings.run((accept, seen) => api.remove(entity, data.oid!, undefined, accept, seen), data.version);
      if (done.ok) navigate({ view: 'list', entity: data.entity });
      else if (done.reload) setVersion(v => v + 1);
    } catch (e) {
      setProblem((e as Error).message);
    }
  };

  const context: Context = {
    entity: data.entity,
    oid: data.oid ?? undefined,
    readOnly: false,
    mobile,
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
        <Group className="not-toolbar">
          {toolbar.map(c => (
            <Button key={c.name} variant="light" title={c.shortcut ?? undefined}
              // A workflow works on the saved object, so not while there are changes.
              disabled={c.workflowType === 'Custom' && (!c.available || Object.keys(changes).length > 0)}
              onClick={() => runCommand(c, custom => workflows.start(custom, data.oid ?? undefined))}>
              {c.title}
            </Button>
          ))}
          {data.oid !== null && <Button variant="subtle" color="red" onClick={remove}>✕</Button>}
          <Button onClick={save} loading={saving} disabled={Object.keys(changes).length === 0}>✓</Button>
        </Group>
      </Group>
      {problem && <Alert color="red" mb="md">{problem}</Alert>}
      {warnings.dialog}
      {workflows.dialog}
      <Stack>{renderItems(data.items, context)}</Stack>
    </div>
  );
}

/** The items with the kept values of features that do not auto-update; values seen for the first time are kept from now on. */
function keep(items: FormItem[], kept: Map<string, Value>): FormItem[] {
  return items.map(i => {
    if (i.kind !== 'feature') return { ...i, items: keep(i.items, kept) };
    if (i.style['auto-update'] !== false) return i;
    if (!kept.has(i.name)) kept.set(i.name, i.value);
    return { ...i, value: kept.get(i.name)! };
  });
}

/** Values as the server takes them: references as their OID, localized texts as they are. */
const toServer = (values: Record<string, Value>) =>
  Object.fromEntries(Object.entries(values).map(([k, v]) => [k, isReference(v) ? v.oid : v]));

interface Context {
  entity: string;
  oid?: number;
  readOnly: boolean;
  /** A small screen: titles are above their controls, there is no room beside them. */
  mobile: boolean;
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
  if (item.kind === 'feature' && item.collection)
    return (
      <div key={key} className="not-field">
        <CollectionView field={item} label={item.style['title-placement'] === 'none' ? undefined : item.title}
          owner={{ entity: context.entity, oid: context.oid }} />
      </div>
    );
  if (item.kind === 'feature') {
    const Control = resolveControl(item);
    const wanted = item.style['title-placement'];
    const placement = context.mobile && wanted === 'left' ? undefined : wanted;
    const control = (
      <Control field={item} mode="form" owner={{ entity: context.entity, oid: context.oid }} readOnly={item.readOnly || context.readOnly}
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
