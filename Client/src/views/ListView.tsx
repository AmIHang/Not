import { useEffect, useState } from 'react';
import { Alert, Box, Button, Group, Title } from '@mantine/core';
import { useDebouncedCallback } from '@mantine/hooks';
import { api, type ListView as List, type Value } from '../api';
import { filterText } from '../display';
import { useOpenedMobile } from '../mobile';
import { ListTable } from './ListTable';
import { SearchBar } from './SearchBar';
import { navigate, parseRoute, replaceRoute } from '../route';

/**
 * A list of an entity: the list says which columns and order, the lookup how to search and filter. It starts with the
 * search and filters it is given and keeps the URL at what they are now, so a link or the back button shows them again.
 */
export function ListView({ entity, list, lookup, q, filters }: {
  entity: string; list?: string; lookup?: string; q?: string; filters?: Record<string, string>;
}) {
  const [data, setData] = useState<List | null>(null);
  const [error, setError] = useState<string | null>(null);
  const mobile = useOpenedMobile();
  const [page, setPage] = useState(1);
  const [orderBy, setOrderBy] = useState<string | undefined>();
  // What the user typed or chose, at once; the server is asked for it a moment later.
  const [search, setSearch] = useState(q ?? '');
  const [changed, setChanged] = useState<Record<string, Value>>({});
  const [asked, setAsked] = useState({ q: q ?? '', filters: filters ?? {} });

  useEffect(() => {
    let cancelled = false;
    const pageSize = data?.pageSize ?? 50;
    api.list(entity, { list, lookup, skip: (page - 1) * pageSize, take: pageSize, q: asked.q || undefined, orderBy, filters: asked.filters, mobile })
      .then(result => { if (!cancelled) { setData(result); setError(null); } })
      .catch(e => !cancelled && setError(e.message));
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the page size comes with the result
  }, [entity, list, lookup, page, asked, orderBy, mobile]);

  const ask = useDebouncedCallback((text: string, values: Record<string, Value>) => {
    // Left meanwhile: the URL is another view's.
    if (parseRoute(window.location.hash).view !== 'list') return;
    const next = { ...asked.filters };
    for (const [name, value] of Object.entries(values)) {
      const sent = filterText(value);
      // Empty is only worth saying for a filter that would filter from the start.
      if (sent !== undefined || data?.filters.find(f => f.name === name)?.initial) next[name] = sent ?? '';
      else delete next[name];
    }
    setAsked({ q: text, filters: next });
    setPage(1);
    replaceRoute({ view: 'list', entity, list, lookup, q: text, filters: next });
  }, 300);
  const change = (text: string, values: Record<string, Value>) => {
    setSearch(text);
    setChanged(values);
    ask(text, values);
  };

  const problem = error && <Alert color="red" title="Error" mb="sm">{error}</Alert>;
  if (!data) return problem;

  const values = { ...Object.fromEntries(data.filters.map(f => [f.name, f.value ?? null])), ...changed };
  return (
    <div className="not-list">
      <Group justify="space-between" mb="sm">
        <Title order={3}>{data.title}</Title>
        <Button onClick={() => navigate({ view: 'form', entity: data.entity, oid: 'new' })}>+</Button>
      </Group>
      <Box mb="sm">
        <SearchBar searchable={data.searchable} search={search} onSearch={text => change(text, changed)}
          fields={data.filters} values={values} onFilter={(name, value) => change(search, { ...changed, [name]: value })}
          onClear={() => change('', Object.fromEntries(data.filters.map(f => [f.name, null])))}
          owner={{ entity: data.entity, lookup: data.lookup }} texts={data.texts} />
      </Box>
      {problem}
      <ListTable data={data} orderBy={orderBy} onOrder={by => { setOrderBy(by); setPage(1); }} page={page} onPage={setPage}
        onRow={row => navigate({ view: 'form', entity: row.entity, oid: row.oid })} />
    </div>
  );
}
