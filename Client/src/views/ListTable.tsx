import { Fragment, type ReactNode } from 'react';
import { Group, Pagination, Table, Text } from '@mantine/core';
import type { Field, ListView as List, Row } from '../api';
import { display } from '../display';
import { useMobile } from '../mobile';

/**
 * The rows of a list page as a table: sortable columns (click again for descending), group rows, the total and
 * the pages. A list view and a collection in a form show their rows with it. On a small screen every row is a card
 * (see not-list--cards): the first column is its heading, the others are below with their titles.
 */
export function ListTable({ data, orderBy, onOrder, page, onPage, onRow, actions }: {
  data: List;
  orderBy?: string;
  onOrder: (orderBy: string) => void;
  page: number;
  onPage: (page: number) => void;
  /** What a click on a row does; rows are not clickable without it. */
  onRow?: (row: Row) => void;
  /** Buttons at the end of each row. */
  actions?: (row: Row) => ReactNode;
}) {
  const sortableBy = (c: Field) => data.sortable && c.type !== 'reference' && c.style.sortable !== false;
  const arrow = (c: Field) => (orderBy === c.name ? ' ▲' : orderBy === `${c.name} desc` ? ' ▼' : '');
  const groupOf = (row: Row) => data.groupBy.map(g => display(row.values[g], data.columns.find(c => c.name === g)!)).join(' · ');
  const cards = useMobile();
  const width = data.columns.length + (actions ? 1 : 0);

  return (
    <>
      <Table highlightOnHover striped={!cards} className={cards ? 'not-list--cards' : undefined}>
        <Table.Thead>
          <Table.Tr>
            {data.columns.map(c => (
              <Table.Th key={c.name} style={{ width: c.style.width as number | undefined, cursor: sortableBy(c) ? 'pointer' : undefined }}
                onClick={sortableBy(c) ? () => onOrder(orderBy === c.name ? `${c.name} desc` : c.name) : undefined}>
                {c.title}{arrow(c)}
              </Table.Th>
            ))}
            {actions && <Table.Th />}
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {data.rows.map((row, i) => {
            const group = groupOf(row);
            return (
              <Fragment key={row.oid}>
                {data.groupBy.length > 0 && (i === 0 || group !== groupOf(data.rows[i - 1])) && (
                  <Table.Tr className="not-list__group"><Table.Td colSpan={width}>{group || '—'}</Table.Td></Table.Tr>
                )}
                <Table.Tr className={onRow ? 'not-list__row' : undefined} onClick={onRow ? () => onRow(row) : undefined}>
                  {data.columns.map(c => <Table.Td key={c.name} data-title={c.title}>{display(row.values[c.name], c)}</Table.Td>)}
                  {actions && <Table.Td className="not-list__actions" onClick={e => e.stopPropagation()}>{actions(row)}</Table.Td>}
                </Table.Tr>
              </Fragment>
            );
          })}
        </Table.Tbody>
      </Table>
      <Group justify="space-between" mt="sm">
        <Text size="sm" c="dimmed">{data.total}</Text>
        {data.total > data.pageSize && <Pagination value={page} onChange={onPage} total={Math.ceil(data.total / data.pageSize)} />}
      </Group>
    </>
  );
}
