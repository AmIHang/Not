// The project's logic: per entity its workflows, rules, events and known objects, each in the layer's file of its own.
import { useState } from 'react';
import { Tabs } from '@mantine/core';
import { UiDesigner } from './Ui';
import { useLeave } from './files';

export function LogicDesigner({ path }: { path: string }) {
  // One entity and layer stay chosen across the kinds.
  const [chosen, setChosen] = useState<string | null>(null);
  const [layer, setLayer] = useState<string | null>(null);
  const [kind, setKind] = useState<string | null>('workflows');
  const leave = useLeave();
  return (
    <Tabs value={kind} onChange={k => k !== kind && leave(() => setKind(k))} keepMounted={false} variant="pills" className="designer-fill">
      <Tabs.List mb="xs">
        <Tabs.Tab value="workflows">Workflows</Tabs.Tab>
        <Tabs.Tab value="rules">Rules</Tabs.Tab>
        <Tabs.Tab value="events">Events</Tabs.Tab>
        <Tabs.Tab value="knowns">Known objects</Tabs.Tab>
      </Tabs.List>
      <Tabs.Panel value="workflows" className="designer-fill"><UiDesigner path={path} kind="workflows" chosen={chosen} setChosen={setChosen} layer={layer} setLayer={setLayer} /></Tabs.Panel>
      <Tabs.Panel value="rules" className="designer-fill"><UiDesigner path={path} kind="rules" chosen={chosen} setChosen={setChosen} layer={layer} setLayer={setLayer} /></Tabs.Panel>
      <Tabs.Panel value="events" className="designer-fill"><UiDesigner path={path} kind="events" chosen={chosen} setChosen={setChosen} layer={layer} setLayer={setLayer} /></Tabs.Panel>
      <Tabs.Panel value="knowns" className="designer-fill"><UiDesigner path={path} kind="knowns" chosen={chosen} setChosen={setChosen} layer={layer} setLayer={setLayer} /></Tabs.Panel>
    </Tabs>
  );
}
