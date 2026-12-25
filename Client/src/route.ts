import { useEffect, useState } from 'react';
import type { Parent } from './api';

/** Where the app is, kept in the URL hash so views can be linked and the back button works. */
export type Route =
  | { view: 'home' }
  | { view: 'list'; entity: string; list?: string; lookup?: string }
  /** A form; a new object with parent goes into the parent's collection, and the parent's form opens again once it is saved. */
  | { view: 'form'; entity: string; oid: number | 'new'; form?: string; parent?: Parent };

export function parseRoute(hash: string): Route {
  const [path, search] = hash.replace(/^#\/?/, '').split('?');
  const params = new URLSearchParams(search);
  const [view, entity, oid] = path.split('/').map(decodeURIComponent);
  if (view === 'list' && entity)
    return { view, entity, list: params.get('list') ?? undefined, lookup: params.get('lookup') ?? undefined };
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

export function useRoute(): Route {
  const [route, setRoute] = useState(() => parseRoute(window.location.hash));
  useEffect(() => {
    const update = () => setRoute(parseRoute(window.location.hash));
    window.addEventListener('hashchange', update);
    return () => window.removeEventListener('hashchange', update);
  }, []);
  return route;
}
