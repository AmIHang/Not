import { useEffect, useState } from 'react';
import { Alert, Button, Card, FileInput, Group, Image, Modal, Stack, Text, Title } from '@mantine/core';
import { ColorField } from '../../../../Client/src/controls/ColorField';
import { api, type ProjectSummary } from './api';

/** The picture in a file, once the browser has read it. */
function load(url: string) {
  return new Promise<HTMLImageElement>((resolve, reject) => {
    const image = document.createElement('img');
    image.onload = () => (image.naturalWidth && image.naturalHeight ? resolve(image) : reject(new Error('The image has no size.')));
    image.onerror = () => reject(new Error('This file is no image the browser can read.'));
    image.src = url;
  });
}

/** The image as a square of this size. fit: whole in the middle circle Android never crops, on the background; else filling the square. */
function draw(image: HTMLImageElement, size: number, fit: boolean, background: string) {
  const canvas = document.createElement('canvas');
  canvas.width = canvas.height = size;
  const context = canvas.getContext('2d')!;
  context.imageSmoothingQuality = 'high';
  if (fit) {
    context.fillStyle = background;
    context.fillRect(0, 0, size, size);
  }
  const { naturalWidth: w, naturalHeight: h } = image;
  const scale = fit ? (0.8 * size) / Math.hypot(w, h) : size / w;
  context.drawImage(image, (size - w * scale) / 2, (size - h * scale) / 2, w * scale, h * scale);
  return canvas;
}

/** Whether the image is an icon already: square, and nowhere transparent. */
function isIcon(image: HTMLImageElement) {
  if (image.naturalWidth !== image.naturalHeight) return false;
  const { data } = draw(image, 192, false, '').getContext('2d')!.getImageData(0, 0, 192, 192);
  for (let i = 3; i < data.length; i += 4)
    if (data[i] < 255) return false;
  return true;
}

/** The application's icon: in the browser's tab, on the sign-in page, on the home screen and in the Android app. */
export function IconCard({ project, icon, onChanged }: { project: ProjectSummary; icon: string | null; onChanged: (p: ProjectSummary, log: string[]) => void }) {
  const [changing, setChanging] = useState(false);
  return (
    <Card withBorder>
      <Group justify="space-between" mb="xs">
        <Title order={5}>Icon</Title>
        <Button size="xs" variant="light" aria-label="Change icon" onClick={() => setChanging(true)}>Change</Button>
      </Group>
      <Group wrap="nowrap">
        {icon && <Image src={api.iconUrl(project.path, icon)} alt="The application's icon" w={64} h={64} radius="md" />}
        <Text size="sm" c="dimmed">{icon ? `Shown in the browser tab, on the sign-in page${project.web?.android ? ', on the home screen and in the Android app' : ' and on the home screen'}.` : 'The application has no icon yet.'}</Text>
      </Group>
      <Modal opened={changing} onClose={() => setChanging(false)} title="Change icon">
        <IconForm project={project} onSaved={(p, log) => { setChanging(false); onChanged(p, log); }} />
      </Modal>
    </Card>
  );
}

/** Asks for an image and makes the icon of it: one that is no icon yet (transparent, or not square) goes onto a background. */
function IconForm({ project, onSaved }: { project: ProjectSummary; onSaved: (p: ProjectSummary, log: string[]) => void }) {
  const [file, setFile] = useState<File | null>(null);
  const [image, setImage] = useState<{ element: HTMLImageElement; fit: boolean } | null>(null);
  const [background, setBackground] = useState('#ffffff');
  const [problem, setProblem] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  useEffect(() => {
    setImage(null); setProblem(null);
    if (!file) return;
    let cancelled = false;
    const url = URL.createObjectURL(file);
    load(url).then(element => { if (!cancelled) setImage({ element, fit: !isIcon(element) }); })
      .catch(e => { if (!cancelled) setProblem((e as Error).message); });
    return () => { cancelled = true; URL.revokeObjectURL(url); };
  }, [file]);

  const png = (size: number) => draw(image!.element, size, image!.fit, background || '#ffffff').toDataURL('image/png');
  const save = async () => {
    setSaving(true); setProblem(null);
    try {
      const base64 = (size: number) => png(size).split(',')[1];
      const saved = await api.setIcon(project.path, base64(192), base64(512));
      onSaved(saved.project, [...saved.log, `Build the client again (npm run build${project.web?.android ? ', and npm run app for the Android app' : ''}) to see the icon in the application.`]);
    } catch (e) {
      setProblem((e as Error).message);
      setSaving(false);
    }
  };
  const preview = image && png(192);
  return (
    <form onSubmit={e => { e.preventDefault(); if (image) void save(); }}>
      <Stack>
        {problem && <Alert color="red">{problem}</Alert>}
        <FileInput label="Image" description="Best 512 × 512 pixels or larger, or an SVG" placeholder="Choose a file" accept="image/*" value={file} onChange={setFile} clearable data-autofocus />
        {image?.fit && <ColorField label="Background" description="The image is transparent or not square, so it goes onto a background." value={background} onChange={setBackground} shown={background || '#ffffff'} />}
        {preview && (
          <Group p="sm" bg="gray.1" style={{ borderRadius: 'var(--mantine-radius-md)' }}>
            <Image src={preview} alt="The icon" w={96} h={96} radius="lg" />
            <Image src={preview} alt="The icon as Android may crop it" w={96} h={96} style={{ clipPath: 'circle(40%)' }} />
            <Text size="xs" c="dimmed" style={{ flex: 1 }}>Right: what stays at least when Android crops the icon to the shape of the device.</Text>
          </Group>
        )}
        <Group justify="flex-end"><Button type="submit" disabled={!image} loading={saving}>Save</Button></Group>
      </Stack>
    </form>
  );
}
