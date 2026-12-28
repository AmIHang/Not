import { useEffect, useState } from 'react';
import type { Parent } from './api';

/** Where the app is, kept in the URL hash so views can be linked and the back button works. */
export type Route =
  | { view: 'home' }
  /** A list; q and filters (by feature, as the server takes them) are what it is searched and filtered by. */
  | { view: 'list'; entity: string; list?: string; lookup?: string; q?: string; filters?: Record<string, string> }
  /** A form; a new object with parent goes into the parent's collection, and the parent's form opens again once it is saved. */
  | { view: 'form'; entity: string; oid: number | 'new'; form?: string; parent?: Parent };

export function parseRoute(hash: string): Route {
  const [path, search] = hash.replace(/^#\/?/, '').split('?');
  const params = new URLSearchParams(search);
  const [view, entity, oid] = path.split('/').map(decodeURIComponent);
  if (view === 'list' && entity)
    return {
      view, entity, list: params.get('list') ?? undefined, lookup: params.get('lookup') ?? undefined, q: params.get('q') ?? undefined,
      filters: Object.fromEntries([...params].filter(([key]) => key.startsWith('f.')).map(([key, value]) => [key.slice(2), value])),
    };
  if (view === 'form' && entity && oid)
    return {
      view, entity, oid: oid === 'new' ? 'new' : Number(oid), form: params.get('form') ?? undefined,
      parent: params.has('parent') ? { entity: params.get('parent')!, oid: Number(params.get('parentOid')), habitat: params.get('habitat')! } : undefined,
    };
  return { view: 'home' };
}

export function href(route: Route): string {
  const params = new URLSearchParams();
  switch (route.view) {
    case 'list':
      if (route.list) params.set('list', route.list);
      if (route.lookup) params.set('lookup', route.lookup);
      if (route.q) params.set('q', route.q);
      for (const [name, value] of Object.entries(route.filters ?? {})) params.set(`f.${name}`, value);
      return `#/list/${encodeURIComponent(route.entity)}${params.size ? `?${params}` : ''}`;
    case 'form':
      if (route.form) params.set('form', route.form);
      if (route.parent) {
        params.set('parent', route.parent.entity);
        params.set('parentOid', String(route.parent.oid));
        params.set('habitat', route.parent.habitat);
      }
      return `#/form/${encodeURIComponent(route.entity)}/${route.oid}${params.size ? `?${params}` : ''}`;
    default:
      return '#/';
  }
}

export function navigate(route: Route) {
  window.location.hash = href(route);
}

const replaced = 'not:route-replaced';

/** Changes the URL of the view shown, e.g. to what a list is filtered by now: no new entry for the back button. */
export function replaceRoute(route: Route) {
  window.history.replaceState(window.history.state, '', href(route));
  window.dispatchEvent(new Event(replaced));
}

/** The route, and a number that changes with every navigation, but not when a view replaces its own route. */
export function useNavigation(): { route: Route; visit: number } {
  const [navigation, setNavigation] = useState(() => ({ route: parseRoute(window.location.hash), visit: 0 }));
  useEffect(() => {
    const update = (visits: number) => () =>
      setNavigation(current => ({ route: parseRoute(window.location.hash), visit: current.visit + visits }));
    const [navigated, replacing] = [update(1), update(0)];
    window.addEventListener('hashchange', navigated);
    window.addEventListener(replaced, replacing);
    return () => {
      window.removeEventListener('hashchange', navigated);
      window.removeEventListener(replaced, replacing);
    };
  }, []);
  return navigation;
}

export const useRoute = (): Route => useNavigation().route;
