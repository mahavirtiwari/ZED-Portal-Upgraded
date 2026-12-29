import { t } from '../content/page-text';
import { stripEmoji } from './noEmoji';
import { romanizeHindi } from './hindiRoman';

/**
 * Voice typing in the website's comment boxes (2026-12-30, the user: "voice to text in web logins, similar to the mobile app").
 * Every comment box (<textarea>) of the three portals gets the apps' mic button in its top right corner: a click listens in English
 * (India), holding it (or Shift + click) in Hindi, written in English letters (hindiRoman.ts, the apps' own file). The words are added
 * to the box and can still be corrected by typing. The browser's own speech service listens (Chrome, Edge, Safari); where there is
 * none (Firefox) no button shows, as on a phone without one. Needs Permissions-Policy: microphone=(self) (SecurityHeaders.cs).
 *
 * One watcher for the whole page, so boxes added later have it too. A box that must not have it (code, a web link): data-no-voice.
 */
interface Recognition {
  lang: string;
  continuous: boolean;
  interimResults: boolean;
  maxAlternatives: number;
  onresult: ((e: { results: ArrayLike<ArrayLike<{ transcript: string }>> }) => void) | null;
  onerror: ((e: { error: string }) => void) | null;
  onend: (() => void) | null;
  start(): void;
  stop(): void;
  abort(): void;
}

const ENGLISH = 'en-IN';
const HINDI = 'hi-IN';
/** How long the button is held for Hindi (ms), as a long press on the phone. */
export const HOLD_MS = 500;
const NOTE_MS = 6000;
/** The start of the box, of a line or point (•), or of a new sentence: a capital letter follows. */
const SENTENCE_START = /(^|[.!?•\n])\s*$/;

/** The words heard after what is in the box, as in the apps (packages/shared/src/speech/dictation.ts, appendDictation). */
export function addWords(current: string, spoken: string, maxLength: number): { text: string; cut: boolean } {
  let words = stripEmoji(romanizeHindi(spoken)).trim().replace(/\s+/g, ' ');
  if (!words) return { text: current, cut: false };
  if (SENTENCE_START.test(current)) words = words.charAt(0).toUpperCase() + words.slice(1);
  const start = current + (current === '' || /\s$/.test(current) ? '' : ' ');
  if (maxLength <= 0 || start.length + words.length <= maxLength) return { text: start + words, cut: false };
  const room = maxLength - start.length;
  return { text: room > 0 ? start + words.slice(0, room).trimEnd() : current, cut: true };
}

const STYLE = `
textarea.zed-voice{padding-right:42px!important}
button.zed-mic{position:absolute;left:0;top:0;z-index:2;box-sizing:border-box;display:flex;align-items:center;justify-content:center;width:28px;height:28px;min-width:0;min-height:0;margin:0;padding:0;border:1px solid #94a3b8;border-radius:50%;background:#fff;color:#334155;box-shadow:none;cursor:pointer;touch-action:manipulation;-webkit-touch-callout:none;user-select:none}
button.zed-mic:hover,button.zed-mic:focus-visible{border-color:#0f766e;color:#0f766e}
button.zed-mic:focus-visible{outline:2px solid #0f766e;outline-offset:1px}
button.zed-mic[hidden]{display:none}
button.zed-mic svg{width:18px;height:18px;fill:currentColor;pointer-events:none}
button.zed-mic.on{background:#b91c1c;border-color:#b91c1c;color:#fff;animation:zed-mic 1.2s ease-in-out infinite}
@keyframes zed-mic{50%{box-shadow:0 0 0 5px rgba(185,28,28,.25)}}
@media (prefers-reduced-motion:reduce){button.zed-mic.on{animation:none}}
.zed-mic-note{position:fixed;z-index:20000;left:50%;bottom:24px;transform:translateX(-50%);width:max-content;max-width:min(92vw,520px);padding:10px 16px;border:1px solid #fff;border-radius:8px;box-shadow:0 4px 16px rgba(0,0,0,.35);background:#1f2937;color:#fff;font-size:14px;line-height:1.4;text-align:center;pointer-events:none}
.zed-mic-note:empty{display:none}
@media print{button.zed-mic,.zed-mic-note{display:none!important}}`;

const MIC = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12,14c1.66,0 2.99,-1.34 2.99,-3L15,5c0,-1.66 -1.34,-3 -3,-3S9,3.34 9,5v6c0,1.66 1.34,3 3,3zM17.3,11c0,3 -2.54,5.1 -5.3,5.1S6.7,14 6.7,11L5,11c0,3.41 2.72,6.23 6,6.72L11,21h2v-3.28c3.28,-0.48 6,-3.3 6,-6.72h-1.7z"/></svg>';

/** Puts the mic on every comment box of the page, now and later. Returns a function that takes it all away again (tests). */
export function voiceTyping(doc: Document): () => void {
  const win = doc.defaultView as (Window & typeof globalThis) & Record<string, unknown>;
  const Speech = (win['SpeechRecognition'] ?? win['webkitSpeechRecognition']) as (new () => Recognition) | undefined;
  if (!Speech) return () => undefined;

  const mics = new Map<HTMLTextAreaElement, HTMLButtonElement>();
  let listening: { box: HTMLTextAreaElement; rec: Recognition } | null = null;
  let noteTimer: ReturnType<typeof setTimeout> | undefined;

  const style = doc.createElement('style');
  style.textContent = STYLE;
  doc.head.append(style);
  const noteBox = doc.createElement('div');
  noteBox.className = 'zed-mic-note';
  noteBox.setAttribute('role', 'status');
  doc.body.append(noteBox);

  const note = (text: string, stay = false) => {
    clearTimeout(noteTimer);
    noteBox.textContent = text;
    if (text && !stay) noteTimer = setTimeout(() => (noteBox.textContent = ''), NOTE_MS);
  };

  /** Each mic inside the top right corner of its box, left of the scroll bar; hidden on a box that cannot be typed in. All the
   *  measuring comes before the moving, so a page with many boxes is laid out once. */
  const place = (list: Iterable<[HTMLTextAreaElement, HTMLButtonElement]>) => {
    const shown = [...list].filter(([box, mic]) => {
      const hide = box.matches(':disabled') || box.readOnly || box.offsetWidth === 0;
      if (mic.hidden !== hide) mic.hidden = hide;
      box.classList.toggle('zed-voice', !hide);
      return !hide;
    });
    const spots = shown.map(([box, mic]) => {
      const b = box.getBoundingClientRect();
      const m = mic.getBoundingClientRect();
      const scrollBar = Math.max(0, box.offsetWidth - box.clientWidth - 2);
      return [
        (parseFloat(mic.style.left) || 0) + b.right - 7 - scrollBar - m.right,
        (parseFloat(mic.style.top) || 0) + b.top + Math.min(6, (b.height - m.height) / 2) - m.top,
      ];
    });
    shown.forEach(([, mic], i) => {
      mic.style.left = `${Math.round(spots[i][0])}px`;
      mic.style.top = `${Math.round(spots[i][1])}px`;
    });
  };

  const stopped = () => {
    if (listening) mics.get(listening.box)?.classList.remove('on');
    listening = null;
  };

  const listen = (box: HTMLTextAreaElement, mic: HTMLButtonElement, lang: string) => {
    if (listening) {
      const same = listening.box === box;
      // A second click ends the sentence; another box's mic takes over.
      if (same) return listening.rec.stop();
      listening.rec.onresult = listening.rec.onerror = listening.rec.onend = null;
      listening.rec.abort();
      stopped();
    }
    const rec = new Speech();
    rec.lang = lang;
    rec.continuous = false;
    rec.interimResults = false;
    rec.maxAlternatives = 1;
    let message = '';
    rec.onresult = (e) => {
      const heard = Array.from(e.results, (r) => r[0]?.transcript ?? '').join(' ');
      if (!box.isConnected || box.matches(':disabled') || box.readOnly) return;
      const { text, cut } = addWords(box.value, heard, box.maxLength);
      if (text !== box.value) {
        box.value = text;
        box.dispatchEvent(new Event('input', { bubbles: true }));
        box.dispatchEvent(new Event('change', { bubbles: true }));
      }
      if (cut) message = t('common.voice.cut', 'Only part of what you said was added: this box takes up to {max} characters.', { max: box.maxLength });
    };
    rec.onerror = (e) => {
      if (e.error === 'aborted') return;
      message = e.error === 'not-allowed' || e.error === 'service-not-allowed'
        ? t('common.voice.notAllowed', 'The microphone is blocked. Please allow the microphone for this website in your browser and try again.')
        : e.error === 'audio-capture' ? t('common.voice.noMicrophone', 'No microphone was found. Please connect one and try again.')
        : e.error === 'no-speech' ? t('common.voice.nothingHeard', 'Nothing was heard. Please try again.')
        : t('common.voice.failed', 'Voice typing could not start, please try again.');
    };
    rec.onend = () => {
      stopped();
      note(message);
    };
    try {
      rec.start();
    } catch {
      note(t('common.voice.failed', 'Voice typing could not start, please try again.'));
      return;
    }
    listening = { box, rec };
    mic.classList.add('on');
    note(lang === HINDI ? t('common.voice.promptHindi', 'Speak now in Hindi') : t('common.voice.prompt', 'Speak now'), true);
  };

  const add = (box: HTMLTextAreaElement) => {
    const mic = doc.createElement('button');
    mic.type = 'button';
    mic.className = 'zed-mic';
    mic.innerHTML = MIC;
    let hold: ReturnType<typeof setTimeout> | undefined;
    let held = false;
    const name = () => {
      const label = t('common.voice.button', 'Speak to type (hold for Hindi)');
      if (mic.title === label) return;
      mic.title = label;
      mic.setAttribute('aria-label', label);
    };
    name();
    mic.addEventListener('pointerenter', () => { name(); place([[box, mic]]); });
    mic.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      held = false;
      clearTimeout(hold);
      if (listening?.box !== box) hold = setTimeout(() => { held = true; listen(box, mic, HINDI); }, HOLD_MS);
    });
    for (const end of ['pointerup', 'pointerleave', 'pointercancel']) mic.addEventListener(end, () => clearTimeout(hold));
    mic.addEventListener('contextmenu', (e) => e.preventDefault());
    mic.addEventListener('click', (e) => {
      // Only the mic: not a label, card or row around the box.
      e.preventDefault();
      e.stopPropagation();
      if (held) { held = false; return; }
      listen(box, mic, e.shiftKey ? HINDI : ENGLISH);
    });
    box.after(mic);
    mics.set(box, mic);
    sizes?.observe(box);
    const parent = mic.parentElement!;
    if (win.getComputedStyle(parent).position === 'static') parent.style.position = 'relative';
    sizes?.observe(parent);
  };

  const remove = (box: HTMLTextAreaElement, mic: HTMLButtonElement) => {
    if (listening?.box === box) listening.rec.abort();
    sizes?.unobserve(box);
    mic.remove();
    mics.delete(box);
  };

  const sizes = 'ResizeObserver' in win ? new win.ResizeObserver(() => place(mics)) : null;
  const scan = () => {
    mics.forEach((mic, box) => { if (!box.isConnected || box.nextElementSibling !== mic) remove(box, mic); });
    doc.querySelectorAll<HTMLTextAreaElement>('textarea:not([data-no-voice])').forEach((box) => { if (!mics.has(box)) add(box); });
    place(mics);
  };
  let waiting = 0;
  const later = () => {
    waiting ||= win.requestAnimationFrame(() => {
      waiting = 0;
      scan();
    });
  };
  const changes = new win.MutationObserver(later);
  changes.observe(doc.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['disabled', 'readonly'] });
  scan();

  return () => {
    changes.disconnect();
    sizes?.disconnect();
    win.cancelAnimationFrame(waiting);
    clearTimeout(noteTimer);
    mics.forEach((mic, box) => { remove(box, mic); box.classList.remove('zed-voice'); });
    noteBox.remove();
    style.remove();
  };
}
