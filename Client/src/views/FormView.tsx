import { useEffect, useRef, useState } from 'react';
import { Alert, Button, Group, Stack, Text, Title } from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, ValidationError, type FormView as Form, type MenuCommand, type Parent, type Value } from '../api';
import { useMobile, useOpenedMobile } from '../mobile';
import { navigate } from '../route';
import { errorTexts, keep, renderItems, toServer, type Context } from './FormItems';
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
        setErrors(errorTexts(e));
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
