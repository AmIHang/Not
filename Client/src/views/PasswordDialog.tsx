import { useState } from 'react';
import { Alert, Button, Group, Modal, PasswordInput, Stack } from '@mantine/core';
import { api, ValidationError, type Me } from '../api';

/** Sets a new password of the signed-in user; the server checks the current one and the new one's length. */
export function PasswordDialog({ texts, onClose }: { texts: NonNullable<Me['texts']>; onClose: () => void }) {
  const [current, setCurrent] = useState('');
  const [password, setPassword] = useState('');
  const [errors, setErrors] = useState<Record<string, string[]>>({});
  const [problem, setProblem] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [saving, setSaving] = useState(false);

  const save = async () => {
    setSaving(true); setErrors({}); setProblem(null);
    try {
      await api.changePassword(current, password);
      setDone(true);
    } catch (e) {
      if (e instanceof ValidationError) setErrors(e.errors);
      else setProblem((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  return (
    <Modal opened onClose={onClose} title={texts.changePassword}>
      {done ? (
        <Stack>
          <Alert color="green">{texts.passwordChanged}</Alert>
          <Group justify="flex-end"><Button onClick={onClose}>OK</Button></Group>
        </Stack>
      ) : (
        <form onSubmit={e => { e.preventDefault(); void save(); }}>
          <Stack>
            {problem && <Alert color="red">{problem}</Alert>}
            <PasswordInput label={texts.currentPassword} value={current} onChange={e => setCurrent(e.currentTarget.value)}
              error={errors.current?.join(' ')} autoComplete="current-password" data-autofocus />
            <PasswordInput label={texts.newPassword} value={password} onChange={e => setPassword(e.currentTarget.value)}
              error={errors.password?.join(' ')} autoComplete="new-password" />
            <Group justify="flex-end"><Button type="submit" loading={saving}>{texts.save}</Button></Group>
          </Stack>
        </form>
      )}
    </Modal>
  );
}
