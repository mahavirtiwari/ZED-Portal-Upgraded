import { stripEmoji } from './noEmoji';

/**
 * 2026-12-30 (rule 46; the user: "In all the text boxes, emojis should be refused"): no text box of the website takes emoji, as in
 * the apps. One listener for the whole page, so every box of the three portals follows, also those added later:
 *  - they are dropped as they are typed or pasted, before the page reads the box ({@link watchTextBoxes});
 *  - and from what is sent, for a text that was saved with one earlier ({@link plainBody}, through start.ts).
 * The server refuses any that still come (Zed.Core/Mobile/NoEmoji.cs). noEmoji.ts is the apps' own file (tools/shared-copies.test.mjs).
 * Password boxes are left alone: a password saved with one must still sign in; a new one is refused (PasswordPolicy).
 */
const TEXT_TYPES = new Set(['text', 'search', 'email', 'url', 'tel']);

type TextBox = HTMLInputElement | HTMLTextAreaElement;

function textBox(target: EventTarget | null): TextBox | null {
  if (target instanceof HTMLTextAreaElement) return target;
  return target instanceof HTMLInputElement && TEXT_TYPES.has(target.type) ? target : null;
}

/** Drops the box's emoji, keeping the cursor where it was; whether there was any. */
function clean(box: TextBox): boolean {
  const value = box.value;
  const plain = stripEmoji(value);
  if (plain === value) return false;
  const caret = box.selectionStart; // null for an e-mail box
  box.value = plain;
  if (caret !== null) {
    const at = stripEmoji(value.slice(0, caret)).length;
    box.setSelectionRange(at, at);
  }
  return true;
}

/** Watches every text box of the page. Capturing: runs before the page's own handlers, so they only ever see the plain text. */
export function watchTextBoxes(doc: Document): void {
  doc.addEventListener('input', (e) => {
    // Hindi and other keyboards that build a letter from several keys (and the Windows emoji panel) end with compositionend.
    if ((e as InputEvent).isComposing) return;
    const box = textBox(e.target);
    if (box) clean(box);
  }, true);
  doc.addEventListener('compositionend', (e) => {
    const box = textBox(e.target);
    // The page has already read the box during the composition: tell it again.
    if (box && clean(box)) box.dispatchEvent(new Event('input', { bubbles: true }));
  }, true);
}

/** The value without emoji, at any depth (passwords as they are); the same object when there is nothing to drop. */
export function plainBody<T>(value: T): T {
  if (typeof value === 'string') return stripEmoji(value) as T;
  if (value instanceof FormData) return plainForm(value) as T;
  if (Array.isArray(value)) {
    const out = value.map((v) => plainBody(v));
    return (out.some((v, i) => v !== value[i]) ? out : value) as T;
  }
  if (value !== null && typeof value === 'object' && Object.getPrototypeOf(value) === Object.prototype) {
    let changed = false;
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(value)) {
      out[k] = /password/i.test(k) ? v : plainBody(v);
      changed ||= out[k] !== v;
    }
    return (changed ? out : value) as T;
  }
  return value;
}

function plainForm(form: FormData): FormData {
  let changed = false;
  const out = new FormData();
  form.forEach((v, k) => {
    if (typeof v !== 'string') return out.append(k, v, v.name);
    const plain = /password/i.test(k) ? v : stripEmoji(v);
    changed ||= plain !== v;
    out.append(k, plain);
  });
  return changed ? out : form;
}
