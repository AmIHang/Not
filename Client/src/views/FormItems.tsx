import type { ReactNode } from 'react';
import { Fieldset, Paper, SimpleGrid, Stack, Tabs, Text } from '@mantine/core';
import { isReference, type FormItem, type FormPart, type ValidationError, type Value } from '../api';
import { CollectionView } from './CollectionView';
import { resolveControl } from '../registry';

/** The items with the kept values of features that do not auto-update; values seen for the first time are kept from now on. */
export function keep(items: FormItem[], kept: Map<string, Value>): FormItem[] {
  return items.map(i => {
    if (i.kind !== 'feature') return { ...i, items: keep(i.items, kept) };
    if (i.style['auto-update'] !== false) return i;
    if (!kept.has(i.name)) kept.set(i.name, i.value);
    return { ...i, value: kept.get(i.name)! };
  });
}

/** Values as the server takes them: references as their OID, localized texts as they are. */
export const toServer = (values: Record<string, Value>) =>
  Object.fromEntries(Object.entries(values).map(([k, v]) => [k, isReference(v) ? v.oid : v]));

/** Per feature, what the server refused; '' has what is about the object as a whole. */
export const errorTexts = (e: ValidationError): Record<string, string> =>
  Object.fromEntries(Object.entries(e.errors).map(([k, v]) => [k, v.join(' ')]));

export interface Context {
  entity: string;
  oid?: number;
  readOnly: boolean;
  /** In a dialog of a workflow: collections are only shown, since what the user does with them would leave the dialog. */
  dialog?: boolean;
  /** A small screen: titles are above their controls, there is no room beside them. */
  mobile: boolean;
  value: (name: string, initial: Value) => Value;
  change: (name: string, value: Value) => void;
  errors: Record<string, string>;
}

/** Items in order; tiles next to each other are shown side by side. */
export function renderItems(items: FormItem[], context: Context): ReactNode[] {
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
        <CollectionView field={context.dialog ? { ...item, collection: { ...item.collection, add: false, edit: false, delete: false } } : item} label={item.style['title-placement'] === 'none' ? undefined : item.title}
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
