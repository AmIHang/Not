import { createContext, useContext, useEffect, useRef, useState } from 'react';
import { Alert, Button, Group, Text } from '@mantine/core';

/**
 * How often the open project's files changed since it was opened (by an editor, an AI agent, git or another designer):
 * the designers load their view again when it grows.
 */
export const FilesRevision = createContext(0);

/**
 * A view of the project's files that follows their changes. view: the one the editor works on; latest: the files as
 * they are now. When they differ, an editor without unsaved changes takes latest (see useOutdated); one with unsaved
 * changes says so and lets the user choose. saved: after a save, its result is both.
 */
export function useFollowedView<T extends { version: string }>(load: () => Promise<T>, deps: unknown[]) {
  const revision = useContext(FilesRevision);
  const [view, setView] = useState<T | null>(null);
  const [latest, setLatest] = useState<T | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const loaded = useRef<string | null>(null);
  const key = JSON.stringify(deps);
  useEffect(() => {
    let cancelled = false;
    load().then(v => {
      if (cancelled) return;
      setLatest(v);
      // Another view (e.g. another kind of file) replaces the one shown; the same one only when the editor takes it.
      setView(current => current && loaded.current === key ? current : v);
      loaded.current = key;
      setProblem(null);
    }).catch(e => !cancelled && setProblem((e as Error).message));
    return () => { cancelled = true; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- load is given anew each render; deps say when it changes
  }, [key, revision]);
  const saved = (v: T) => { setView(v); setLatest(v); };
  return { view, latest, saved, problem };
}

/**
 * Whether the files changed since the editor's view was loaded: without unsaved changes (and not while saving) the
 * editor takes them at once; with them, it shows a notice (true) with a button that takes them.
 */
export function useOutdated<T extends { version: string }>(view: T, latest: T | null, dirty: boolean, saving: boolean, take: (v: T) => void) {
  const outdated = latest != null && latest.version !== view.version;
  useEffect(() => {
    if (outdated && !dirty && !saving) take(latest!);
  }, [outdated, dirty, saving, latest, take]);
  return outdated && dirty && !saving;
}

/** The notice of an editor whose files changed while it has unsaved changes. */
export function OutdatedNotice({ onTake }: { onTake: () => void }) {
  return (
    <Alert color="yellow" m="xs" title="The files changed outside the designer">
      <Text size="sm">An editor, an AI agent or git changed them while you have unsaved changes here, so saving fails. Load them to go on from what they say now.</Text>
      <Group justify="flex-end" mt="xs">
        <Button size="xs" variant="light" color="yellow" onClick={onTake}>Load them (drop my changes)</Button>
      </Group>
    </Alert>
  );
}
