import { useEffect, useState } from 'react';
import { Alert, Button, Group, SimpleGrid, TextInput, Title } from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, type ListView as List, type Value } from '../api';
import { resolveControl } from '../registry';
import { filterText } from '../display';
import { ListTable } from './ListTable';
import { navigate } from '../route';

/** A list of an entity: the list says which columns and order, the lookup how to search and filter. */
export function ListView({ entity, list, lookup }: { entity: string; list?: string; lookup?: string }) {
  const [data, setData] = useState<List | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const [q] = useDebouncedValue(search, 300);
  const [orderBy, setOrderBy] = useState<string | undefined>();
  const [filters, setFilters] = useState<Record<string, Value>>({});

  useEffect(() => { setPage(1); }, [q, orderBy, filters, entity, list, lookup]);

  useEffect(() => {
    let cancelled = false;
    const pageSize = data?.pageSize ?? 50;
    const sent = Object.fromEntries(Object.entries(filters).map(([k, v]) => [k, filterText(v)]).filter(([, v]) => v !== undefined)) as Record<string, string>;
    api.list(entity, { list, lookup, skip: (page - 1) * pageSize, take: pageSize, q: q || undefined, orderBy, filters: sent })
      .then(result => { if (!cancelled) { setData(result); setError(null); } })
      .catch(e => !cancelled && setError(e.message));
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the page size comes with the result
  }, [entity, list, lookup, page, q, orderBy, filters]);

  if (error) return <Alert color="red" title="Error">{error}</Alert>;
  if (!data) return null;

  return (
    <div className="not-list">
      <Group justify="space-between" mb="sm">
        <Title order={3}>{data.title}</Title>
        <Button onClick={() => navigate({ view: 'form', entity: data.entity, oid: 'new' })}>+</Button>
      </Group>
      {(data.searchable || data.filters.length > 0) && (
        <SimpleGrid cols={{ base: 1, sm: 2, md: 4 }} mb="sm">
          {data.searchable && <TextInput placeholder="…" value={search} onChange={e => setSearch(e.currentTarget.value)} />}
          {data.filters.map(f => {
            const Control = resolveControl(f);
            return <Control key={f.name} field={f} label={f.title} mode="filter" readOnly={false}
              owner={{ entity: data.entity, lookup: data.lookup }} value={filters[f.name] ?? null}
              onChange={v => setFilters(current => ({ ...current, [f.name]: v }))} />;
          })}
        </SimpleGrid>
      )}
      <ListTable data={data} orderBy={orderBy} onOrder={setOrderBy} page={page} onPage={setPage}
        onRow={row => navigate({ view: 'form', entity: row.entity, oid: row.oid })} />
    </div>
  );
}
