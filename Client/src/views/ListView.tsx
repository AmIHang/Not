import { Fragment, useEffect, useState } from 'react';
import { Alert, Button, Group, Pagination, SimpleGrid, Table, Text, TextInput, Title } from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { api, type Field, type ListView as List, type Value } from '../api';
import { resolveControl } from '../registry';
import { display, filterText } from '../display';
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

  const sortableBy = (c: Field) => data.sortable && c.type !== 'reference' && c.style.sortable !== false;
  const sortBy = (c: Field) => setOrderBy(orderBy === c.name ? `${c.name} desc` : c.name);
  const arrow = (c: Field) => (orderBy === c.name ? ' ▲' : orderBy === `${c.name} desc` ? ' ▼' : '');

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
      <Table highlightOnHover striped>
        <Table.Thead>
          <Table.Tr>
            {data.columns.map(c => (
              <Table.Th key={c.name} style={{ width: c.style.width as number | undefined, cursor: sortableBy(c) ? 'pointer' : undefined }}
                onClick={sortableBy(c) ? () => sortBy(c) : undefined}>
                {c.title}{arrow(c)}
              </Table.Th>
            ))}
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {data.rows.map((row, i) => {
            const group = data.groupBy.map(g => display(row.values[g], data.columns.find(c => c.name === g)!)).join(' · ');
            const previous = i === 0 ? null : data.groupBy.map(g => display(data.rows[i - 1].values[g], data.columns.find(c => c.name === g)!)).join(' · ');
            return (
              <Fragment key={row.oid}>
                {data.groupBy.length > 0 && group !== previous && (
                  <Table.Tr className="not-list__group"><Table.Td colSpan={data.columns.length}>{group || '—'}</Table.Td></Table.Tr>
                )}
                <Table.Tr className="not-list__row" onClick={() => navigate({ view: 'form', entity: row.entity, oid: row.oid })}>
                  {data.columns.map(c => <Table.Td key={c.name}>{display(row.values[c.name], c)}</Table.Td>)}
                </Table.Tr>
              </Fragment>
            );
          })}
        </Table.Tbody>
      </Table>
      <Group justify="space-between" mt="sm">
        <Text size="sm" c="dimmed">{data.total}</Text>
        {data.total > data.pageSize && <Pagination value={page} onChange={setPage} total={Math.ceil(data.total / data.pageSize)} />}
      </Group>
    </div>
  );
}
