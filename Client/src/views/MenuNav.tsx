import { NavLink } from '@mantine/core';
import { useHotkeys } from '@mantine/hooks';
import type { MenuItem } from '../api';
import { navigate, type Route } from '../route';

type Command = Extract<MenuItem, { kind: 'command' }>;

/** Where a command goes: a list (View) or a form for a new object (Add). */
export function routeOf(command: Command): Route {
  const open = command.open;
  return 'list' in open
    ? { view: 'list', entity: open.list, list: open.name, lookup: open.lookup }
    : { view: 'form', entity: open.form, oid: 'new', form: open.name };
}

/** A menu as navigation: groups open into their items; commands with a shortcut also run by keyboard. */
export function MenuNav({ items }: { items: MenuItem[] }) {
  const commands = flatten(items).filter(c => c.shortcut);
  useHotkeys(commands.map(c => [c.shortcut!.replace(/Ctrl/i, 'mod').toLowerCase(), () => navigate(routeOf(c))]));
  return <>{items.map(item => <Item key={item.name} item={item} />)}</>;
}

function Item({ item }: { item: MenuItem }) {
  if (item.kind === 'group')
    return (
      <NavLink label={item.title} defaultOpened childrenOffset="sm">
        {item.items.map(child => <Item key={child.name} item={child} />)}
      </NavLink>
    );
  return <NavLink label={item.title} description={item.shortcut ?? undefined} onClick={() => navigate(routeOf(item))} />;
}

function flatten(items: MenuItem[]): Command[] {
  return items.flatMap(i => (i.kind === 'group' ? flatten(i.items) : [i]));
}
