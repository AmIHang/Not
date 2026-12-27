import { createContext, useContext, useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { Alert, Button, Group, Modal, Text } from '@mantine/core';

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

/** What the editors on the page have not saved, and how to leave them: see UnsavedGuard. */
type Leave = (go: () => void, stay?: () => void) => void;
const Unsaved = createContext<{ report: (id: string, dirty: boolean) => void; leave: Leave }>({
  report: () => { /* no guard: nothing asks */ },
  leave: go => go(),
});

/**
 * Keeps unsaved changes from being lost unasked: the editors report theirs (useUnsaved), and whatever takes an editor
 * away (another tab, another project, closing the page) goes through leave (useLeave), which asks first when there are.
 */
export function UnsavedGuard({ children }: { children: ReactNode }) {
  const dirty = useRef(new Set<string>());
  const [asking, setAsking] = useState<{ go: () => void; stay?: () => void } | null>(null);
  const value = useMemo(() => ({
    report: (id: string, d: boolean) => { if (d) dirty.current.add(id); else dirty.current.delete(id); },
    leave: ((go, stay) => { if (unsaved(dirty.current)) setAsking({ go, stay }); else go(); }) as Leave,
  }), []);
  useEffect(() => {
    const warn = (e: BeforeUnloadEvent) => { if (unsaved(dirty.current)) e.preventDefault(); };
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, []);
  const drop = () => { const go = asking!.go; setAsking(null); go(); };
  const stay = () => { const back = asking?.stay; setAsking(null); back?.(); };
  return (
    <Unsaved.Provider value={value}>
      {children}
      <Modal opened={asking != null} onClose={stay} title="Unsaved changes" centered>
        <Text size="sm">You changed things here that are not saved yet. If you go on, the changes are lost.</Text>
        <Group justify="flex-end" mt="md">
          <Button variant="default" onClick={stay} data-autofocus>Stay here</Button>
          <Button color="red" onClick={drop}>Drop my changes</Button>
        </Group>
      </Modal>
    </Unsaved.Provider>
  );
}

/**
 * Whether an editor has unsaved changes, or the field being typed in has text it takes only when left (its value is
 * not the one it was shown with).
 */
function unsaved(dirty: Set<string>) {
  const field = document.activeElement;
  const typing = (field instanceof HTMLInputElement || field instanceof HTMLTextAreaElement) && !field.readOnly
    && field.value !== field.defaultValue;
  return dirty.size > 0 || typing;
}

/** Tells the guard whether this editor has unsaved changes (none once it is gone). */
export function useUnsaved(dirty: boolean) {
  const { report } = useContext(Unsaved);
  const id = useId();
  useEffect(() => {
    report(id, dirty);
    return () => report(id, false);
  }, [report, id, dirty]);
}

/** Does go when no editor has unsaved changes, else once the user agrees to drop them (stay when they do not). */
export const useLeave = () => useContext(Unsaved).leave;
