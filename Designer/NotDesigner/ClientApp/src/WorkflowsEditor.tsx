// An entity's workflows: steps the server runs for an object when a menu command starts them. A workflow of below
// can be overridden by one of the same name; the file's own ones are edited here, with a step builder.
import { useState, type ReactNode } from 'react';
import { ActionIcon, Alert, Badge, Button, Group, Stack, Text, TextInput, Title, Tooltip } from '@mantine/core';
import { ui as uiApi, type UiEntity, type UiView, type Yaml, type YamlObject } from './api';
import { StepBuilder } from './StepBuilder';
import { ExpressionField } from './uiFields';
import { entriesOf, get, isObject, set } from './uiState';

interface Row { id: string; name: string; below?: YamlObject; own?: YamlObject }

const ROOT = 'System.Object';

export function WorkflowsEditor({ path, entity, entities, own, languages, saved, origin, onChange }: {
  path: string; entity: UiEntity; entities: string[]; own: YamlObject | null; languages: string[];
  /** Whether what the file sets for the entity is saved (a command may start only a saved workflow). */
  saved: boolean;
  origin: (unit: string) => ReactNode; onChange: (step: (own: YamlObject) => void) => void;
}) {
  const below = entriesOf(entity.below, 'workflows');
  const mine = entriesOf(own ?? undefined, 'workflows');
  const rows: Row[] = [
    ...below.map(b => ({ id: b.id, name: String(b.entry.name), below: b.entry, own: mine.find(m => m.id === b.id)?.entry })),
    ...mine.filter(m => !below.some(b => b.id === m.id)).map(m => ({ id: m.id, name: String(m.entry.name), own: m.entry })),
  ];
  const [chosen, setChosen] = useState<string | null>(rows[0]?.id ?? null);
  const [name, setName] = useState('');
  const [menu, setMenu] = useState<{ ok: boolean; text: string } | null>(null);
  const row = rows.find(r => r.id === chosen);

  const editList = (step: (list: YamlObject[]) => void) => onChange(o => {
    const list = (Array.isArray(o.workflows) ? o.workflows.filter(isObject) : []) as YamlObject[];
    step(list);
    set(o, ['workflows'], list.length ? list : undefined);
  });
  const put = (id: string, entry: YamlObject | undefined) => editList(list => {
    const i = list.findIndex(w => entriesOf({ workflows: [w] }, 'workflows')[0]?.id === id);
    if (entry === undefined) { if (i >= 0) list.splice(i, 1); }
    else if (i >= 0) list[i] = entry;
    else list.push(entry);
  });

  /**
   * A command that starts the workflow, in the layer's UI file: for an entity in its form's toolbar (for the object
   * the form shows), for System.Object in the main menu (for no object). Saved at once.
   */
  const addCommand = async (workflow: string) => {
    setMenu(null);
    try {
      const view: UiView = await uiApi.load(path, 'ui');
      const current = structuredClone(view.entities.find(e => e.fullName === entity.fullName)?.own ?? {}) as YamlObject;
      const root = entity.fullName === ROOT;
      const menuName = root ? 'main' : 'toolbar';
      const items = (get(current, ['menus', menuName, 'items']) as Yaml[] | undefined) ?? [];
      if (items.some(i => isObject(i) && get(i, ['command', 'workflowName']) === workflow))
        return setMenu({ ok: true, text: `The ${menuName} menu starts ${workflow} already.` });
      const command: YamlObject = { name: workflow, title: { '': workflow }, workflowType: 'Custom', workflowName: workflow };
      if (!root) command.contextObject = 'this';
      set(current, ['menus', menuName, 'items'], [...items, { command }]);
      await uiApi.save(path, view.version, view.layer, { [entity.fullName]: current }, 'ui');
      setMenu({ ok: true, text: `Added to the ${menuName} menu of ${entity.fullName.split('.').pop()} in ${view.file ?? 'the UI file'}: change its title in the UI tab.` });
    } catch (e) {
      setMenu({ ok: false, text: (e as Error).message });
    }
  };

  const names = entity.members.map(m => m.name).concat('context', 'session');
  const nameError = name && !/^[A-Za-z_][A-Za-z0-9_]*$/.test(name) ? 'Not a name' : rows.some(r => r.name === name) ? 'Taken' : null;
  return (
    <div className="ui-split">
      <Stack gap={0} className="ui-list">
        {rows.map(r => (
          <div key={r.id} className={`rl-row${chosen === r.id ? ' rl-chosen' : ''}`} onClick={() => setChosen(r.id)}>
            <Group gap={4} wrap="nowrap" justify="space-between">
              <Text size="sm" fw={500} truncate>{r.name}</Text>
              {r.own && <span className={r.below ? 'ui-set-dot ui-override-dot' : 'ui-set-dot'} />}
            </Group>
            <Text size="xs" c="dimmed">{(Array.isArray((r.own ?? r.below)!.steps) ? ((r.own ?? r.below)!.steps as Yaml[]).length : 0)} steps
              {(r.own ?? r.below)!.condition ? ' · conditional' : ''}</Text>
          </div>
        ))}
        {rows.length === 0 && <Text size="xs" c="dimmed" p="xs">No workflows yet.</Text>}
        <Group gap={4} mt="xs" wrap="nowrap" align="flex-start">
          <TextInput size="xs" placeholder="New workflow" value={name} error={nameError} onChange={e => setName(e.currentTarget.value)} style={{ flex: 1 }} />
          <ActionIcon size="md" variant="light" disabled={!name || !!nameError} title="Add the workflow"
            onClick={() => { put(`Custom:${name}`, { name, steps: [] }); setChosen(`Custom:${name}`); setName(''); }}>+</ActionIcon>
        </Group>
      </Stack>
      {row && (() => {
        const workflow = row.own ?? row.below!;
        const editable = !!row.own;
        const edit = (step: (w: YamlObject) => void) => { const next = structuredClone(workflow); step(next); put(row.id, next); };
        return (
          <Stack key={row.id} gap="sm" style={{ flex: 1, minWidth: 0 }}>
            <Group justify="space-between">
              <Group gap={6}><Title order={5}>{row.name}</Title>{origin(`workflows/${row.id}`)}</Group>
              <Group gap={4}>
                <Tooltip label={saved ? 'A command that starts it, in the UI file (saved at once)' : 'Save first: a command may start only a saved workflow'}>
                  <Button size="compact-xs" variant="light" disabled={!saved} onClick={() => void addCommand(row.name)}>
                    {entity.fullName === ROOT ? 'Start it from the main menu' : "Start it from the form's toolbar"}</Button>
                </Tooltip>
                {row.below && !row.own && (
                  <Tooltip label="A workflow of the same name here replaces the one below">
                    <Button size="compact-xs" variant="light" onClick={() => put(row.id, structuredClone(row.below!))}>Override</Button>
                  </Tooltip>
                )}
                {row.below && row.own && <Button size="compact-xs" variant="subtle" onClick={() => put(row.id, undefined)}>Reset to below</Button>}
                {!row.below && <Button size="compact-xs" color="red" variant="light" onClick={() => { put(row.id, undefined); setChosen(null); }}>Delete</Button>}
              </Group>
            </Group>
            {menu && <Alert color={menu.ok ? 'green' : 'red'} withCloseButton onClose={() => setMenu(null)}>{menu.text}</Alert>}
            {!editable && <Badge variant="light" color="gray">From below: Override to change it here</Badge>}
            <div style={editable ? undefined : { pointerEvents: 'none', opacity: 0.7 }}>
              <Stack gap="sm">
                <ExpressionField key={`condition:${String(workflow.condition ?? '')}`} label="Available only while (expression on the object; also its commands)"
                  value={String(workflow.condition ?? '')} names={names} placeholder="e.g. Active" onChange={v => edit(w => set(w, ['condition'], v))} />
                <StepBuilder steps={(Array.isArray(workflow.steps) ? workflow.steps.filter(isObject) : []) as YamlObject[]} entity={entity} entities={entities}
                  languages={languages} onChange={step => edit(w => { const steps = structuredClone((Array.isArray(w.steps) ? w.steps : []) as YamlObject[]); step(steps); w.steps = steps; })} />
              </Stack>
            </div>
          </Stack>
        );
      })()}
    </div>
  );
}
