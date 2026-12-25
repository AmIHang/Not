import type { ControlProps } from '@not/ui';
import './PhoneBox.less';

/**
 * A project's own control, without Mantine: a phone number input that follows the feature's mask
 * (style mask: "+00 000 0000", 0 = a digit) while typing.
 */
export function PhoneBox({ field, value, onChange, label, error, readOnly, mode }: ControlProps) {
  const mask = typeof field.style.mask === 'string' ? field.style.mask : null;
  const format = (text: string) => (mask ? applyMask(mask, text) : text);
  return (
    <label className={`phone-box${error ? ' phone-box--error' : ''}`}>
      {label && <span className="phone-box__label">{label}{mode === 'form' && field.required && ' *'}</span>}
      <span className="phone-box__field">
        <span className="phone-box__icon" aria-hidden>☎</span>
        <input type="tel" value={(value as string | null) ?? ''} readOnly={readOnly} placeholder={mask ?? undefined}
          maxLength={field.maxLength} onChange={e => onChange(e.currentTarget.value === '' ? null : format(e.currentTarget.value))} />
      </span>
      {error && <span className="phone-box__error">{error}</span>}
    </label>
  );
}

/** Digits of the text placed into the mask's 0s; other mask characters are copied while digits follow. */
function applyMask(mask: string, text: string): string {
  const digits = text.replace(/\D/g, '');
  let result = '';
  let d = 0;
  for (const m of mask) {
    if (d >= digits.length) break;
    result += m === '0' ? digits[d++] : m;
  }
  return result + digits.slice(d);
}
