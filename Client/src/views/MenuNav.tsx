import { Box, NavLink } from '@mantine/core';
import { useHotkeys } from '@mantine/hooks';
import type { MenuCommand, MenuItem } from '../api';
import { navigate, type Route } from '../route';

type Opening = Extract<MenuCommand, { workflowType: 'View' | 'Add' }>;
type Custom = Extract<MenuCommand, { workflowType: 'Custom' }>;

/** Where a command goes: a list (View) or a form for a new object (Add). */
export function routeOf(command: Opening): Route {
  const open = command.open;
  return 'list' in open
    ? { view: 'list', entity: open.list, list: open.name, lookup: open.lookup }
    : { view: 'form', entity: open.form, oid: 'new', form: open.name };
}

/** Runs a command: opens its list or form, or starts its workflow with `run` (see useWorkflows). */
export function runCommand(command: MenuCommand, run: (command: Custom) => void) {
  if (command.workflowType === 'Custom') run(command);
  else navigate(routeOf(command));
}

/** A menu as navigation: groups open into their items; commands with a shortcut also run by keyboard. onChosen: the user clicked a command. */
export function MenuNav({ items, run, onChosen }: { items: MenuItem[]; run: (command: Custom) => void; onChosen: () => void }) {
  const commands = flatten(items).filter(c => c.shortcut);
  useHotkeys(commands.map(c => [c.shortcut!.replace(/Ctrl/i, 'mod').toLowerCase(), () => runCommand(c, run)]));
  return <>{items.map(item => <Item key={item.name} item={item} run={run} onChosen={onChosen} />)}</>;
}

function Item({ item, run, onChosen }: { item: MenuItem; run: (command: Custom) => void; onChosen: () => void }) {
  if (item.kind === 'group')
    return (
      <NavLink label={item.title} defaultOpened childrenOffset="sm">
        {item.items.map(child => <Item key={child.name} item={child} run={run} onChosen={onChosen} />)}
      </NavLink>
    );
  return (
    <NavLink label={item.title} description={item.shortcut && <Box component="span" visibleFrom="sm">{item.shortcut}</Box>}
      disabled={item.workflowType === 'Custom' && !item.available} onClick={() => { runCommand(item, run); onChosen(); }} />
  );
}

export function flatten(items: MenuItem[]): MenuCommand[] {
  return items.flatMap(i => (i.kind === 'group' ? flatten(i.items) : [i]));
}
