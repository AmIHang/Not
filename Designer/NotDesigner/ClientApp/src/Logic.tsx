// The project's logic: per entity its rules (then its workflows and events), each in the layer's file of its own.
import { useState } from 'react';
import { Tabs } from '@mantine/core';
import { UiDesigner } from './Ui';

export function LogicDesigner({ path }: { path: string }) {
  // One entity stays chosen across the kinds.
  const [chosen, setChosen] = useState<string | null>(null);
  return (
    <Tabs defaultValue="rules" keepMounted={false} variant="pills">
      <Tabs.List mb="xs">
        <Tabs.Tab value="rules">Rules</Tabs.Tab>
      </Tabs.List>
      <Tabs.Panel value="rules"><UiDesigner path={path} kind="rules" chosen={chosen} setChosen={setChosen} /></Tabs.Panel>
    </Tabs>
  );
}
