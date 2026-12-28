import { useEffect, useState } from 'react';
import { ActionIcon, Alert, Button, Group, Modal, Stack, Text } from '@mantine/core';
import { api, type Field, type ListView as List, type Row } from '../api';
import { useOpenedMobile } from '../mobile';
import { navigate } from '../route';
import { ListTable } from './ListTable';
import { useWarnings } from './Warnings';

/**
 * A collection in a form: the objects that belong to the form's object, page by page from the server, and what the
 * user may do with them there: add one (its form opens with the object as parent), open one, delete one.
 */
export function CollectionView({ field, label, owner }: { field: Field; label?: string; owner: { entity: string; oid?: number } }) {
  const collection = field.collection!;
  const [data, setData] = useState<List | null>(null);
  const [page, setPage] = useState(1);
  const [orderBy, setOrderBy] = useState<string | undefined>();
  const [version, setVersion] = useState(0);
  const [deleting, setDeleting] = useState<Row | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const mobile = useOpenedMobile();

  useEffect(() => {
    if (owner.oid === undefined) return;
    let cancelled = false;
    const take = data?.pageSize;
    api.collection(owner.entity, owner.oid, field.name, { list: collection.list, skip: take ? (page - 1) * take : 0, take, orderBy, mobile })
      .then(result => !cancelled && setData(result))
      .catch(e => !cancelled && setProblem(e.message));
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- the page size comes with the result
  }, [owner.entity, owner.oid, field.name, collection.list, page, orderBy, version, mobile]);

  const warnings = useWarnings();
  const remove = (row: Row) => {
    setDeleting(null);
    warnings.run((accept, seen) => api.remove(row.entity, row.oid, { entity: owner.entity, oid: owner.oid!, habitat: field.name }, accept, seen), row.version)
      .then(done => (done.ok || done.reload) && setVersion(v => v + 1))
      .catch(e => setProblem(e.message));
  };

  return (
    <div className="not-collection">
      <Group justify="space-between" mb="xs">
        {label ? <Text fw={500} size="sm">{label}</Text> : <span />}
        {collection.add && owner.oid !== undefined && (
          <Button size="xs" variant="light" onClick={() => navigate({
            view: 'form', entity: field.target!, oid: 'new', form: collection.addForm ?? undefined,
            parent: { entity: owner.entity, oid: owner.oid!, habitat: field.name },
          })}>+ {collection.texts.new}</Button>
        )}
      </Group>
      {problem && <Alert color="red" withCloseButton onClose={() => setProblem(null)} mb="xs">{problem}</Alert>}
      {data && (
        <ListTable data={data} orderBy={orderBy} onOrder={setOrderBy} page={page} onPage={setPage}
          onRow={collection.edit ? row => navigate({ view: 'form', entity: row.entity, oid: row.oid, form: collection.editForm ?? undefined }) : undefined}
          actions={collection.delete ? row => <ActionIcon variant="subtle" color="red" onClick={() => setDeleting(row)}>✕</ActionIcon> : undefined} />
      )}
      {warnings.dialog}
      <Modal opened={deleting !== null} onClose={() => setDeleting(null)} centered withCloseButton={false}>
        {deleting && (
          <Stack>
            <Text>{collection.texts.deleteQuestion.replace('{0}', deleting.text)}</Text>
            <Group justify="flex-end">
              <Button variant="default" onClick={() => setDeleting(null)}>{collection.texts.no}</Button>
              <Button color="red" onClick={() => remove(deleting)}>{collection.texts.yes}</Button>
            </Group>
          </Stack>
        )}
      </Modal>
    </div>
  );
}
