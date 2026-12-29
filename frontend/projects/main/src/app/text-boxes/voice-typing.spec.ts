import { addWords, HOLD_MS, voiceTyping } from './voice-typing';

class FakeSpeech {
  static last: FakeSpeech;
  lang = '';
  onresult: ((e: unknown) => void) | null = null;
  onerror: ((e: unknown) => void) | null = null;
  onend: (() => void) | null = null;
  start = vi.fn();
  stop = vi.fn();
  abort = vi.fn();
  constructor() { FakeSpeech.last = this; }
  hear(text: string) { this.onresult?.({ results: [[{ transcript: text }]] }); this.onend?.(); }
  fail(error: string) { this.onerror?.({ error }); this.onend?.(); }
}

describe('Voice typing in the comment boxes', () => {
  let stop: () => void = () => undefined;
  const frame = () => new Promise<void>((r) => setTimeout(r, 40));
  const box = () => document.querySelector<HTMLTextAreaElement>('#v textarea')!;
  const mic = () => document.querySelector<HTMLButtonElement>('#v .zed-mic')!;
  const note = () => document.querySelector('.zed-mic-note')?.textContent;

  beforeEach(() => {
    (window as unknown as Record<string, unknown>)['webkitSpeechRecognition'] = FakeSpeech;
    // jsdom lays nothing out: every element would count as not shown.
    vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockReturnValue(300);
    document.body.insertAdjacentHTML('beforeend', '<div id="v"><textarea></textarea></div>');
    stop = voiceTyping(document);
  });
  afterEach(() => {
    stop();
    document.querySelector('#v')?.remove();
    delete (window as unknown as Record<string, unknown>)['webkitSpeechRecognition'];
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('a click listens in English and adds the words, telling the page', () => {
    const typed = vi.fn();
    box().addEventListener('input', () => typed(box().value));
    box().value = 'Register checked.';
    mic().click();
    expect(FakeSpeech.last.lang).toBe('en-IN');
    expect(FakeSpeech.last.start).toHaveBeenCalled();
    expect(mic().classList).toContain('on');
    expect(note()).toBe('Speak now');
    FakeSpeech.last.hear('all entries are fine 👍');
    expect(typed).toHaveBeenLastCalledWith('Register checked. All entries are fine');
    expect(mic().classList).not.toContain('on');
    expect(note()).toBe('');
  });

  it('holding it listens in Hindi, written in English letters; letting go does not start English', () => {
    vi.useFakeTimers();
    mic().dispatchEvent(new MouseEvent('pointerdown', { bubbles: true }));
    vi.advanceTimersByTime(HOLD_MS);
    const hindi = FakeSpeech.last;
    expect(hindi.lang).toBe('hi-IN');
    mic().dispatchEvent(new MouseEvent('pointerup', { bubbles: true }));
    mic().click();
    expect(FakeSpeech.last).toBe(hindi);
    expect(hindi.stop).not.toHaveBeenCalled();
    hindi.hear('मशीन ठीक है');
    expect(box().value).toBe('Machine theek hai');
  });

  it('a second click ends the sentence', () => {
    mic().click();
    mic().click();
    expect(FakeSpeech.last.stop).toHaveBeenCalled();
  });

  it('says so when the microphone is blocked, and when the words did not all fit', () => {
    mic().click();
    FakeSpeech.last.fail('not-allowed');
    expect(note()).toContain('allow the microphone');
    box().maxLength = 8;
    mic().click();
    FakeSpeech.last.hear('good condition');
    expect(box().value).toBe('Good con');
    expect(note()).toContain('up to 8 characters');
  });

  it('boxes added later get it too; not read-only, disabled or code boxes; it goes with its box', async () => {
    const host = document.querySelector('#v')!;
    host.insertAdjacentHTML('beforeend', '<fieldset disabled><textarea id="off"></textarea></fieldset><textarea id="code" data-no-voice></textarea><p><textarea id="late"></textarea></p>');
    box().readOnly = true;
    await frame();
    const of = (id: string) => host.querySelector(`#${id}`)!.nextElementSibling as HTMLButtonElement | null;
    expect(mic().hidden).toBe(true);
    expect(of('off')!.hidden).toBe(true);
    expect(of('code')?.classList.contains('zed-mic')).toBeFalsy();
    expect(of('late')!.hidden).toBe(false);
    host.querySelector('#late')!.remove();
    await frame();
    expect(host.querySelectorAll('.zed-mic').length).toBe(2);
  });

  it('adds the words as the apps do', () => {
    expect(addWords('', 'ok', 0).text).toBe('Ok');
    expect(addWords('Lock is', 'broken', -1).text).toBe('Lock is broken');
    expect(addWords('• Lock fixed\n• ', 'register kept', -1).text).toBe('• Lock fixed\n• Register kept');
    expect(addWords('Cost', '₹500', -1).text).toBe('Cost Rs 500');
    expect(addWords('full', 'more', 4)).toEqual({ text: 'full', cut: true });
  });
});
