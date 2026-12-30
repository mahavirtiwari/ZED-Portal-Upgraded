import { captureReal, checkReal } from '../src/photo/realCapture';
import { bytesOf, greyFromNative, judgeReal, RealTries, UNSURE_TRIES, type GreyPicture, type RealVerdict } from '../src/photo/realPicture';
import type { NativeGreyPicture } from '../src/native/NativeZedDevice';
import { twoViews, type SceneName, type View } from './helpers/twoViews';

/**
 * Is it the real thing or a picture of a screen (2026-12-30)? The pictures are drawn (helpers/twoViews.ts): they show that the
 * geometry works and that a change does not break it, not how often real phones and rooms are judged right.
 */
jest.setTimeout(60000);

const drawn = new Map<string, { first: GreyPicture; second: GreyPicture }>();
const pair = (name: SceneName, seed: number, view: View = {}) => {
  const key = `${name} ${seed} ${JSON.stringify(view)}`;
  if (!drawn.has(key)) drawn.set(key, twoViews(name, seed, view));
  return drawn.get(key)!;
};
const judge = (name: SceneName, seed: number, view: View = {}, label = false) => {
  const { first, second } = pair(name, seed, view);
  return judgeReal(first, second, label);
};
const MACHINE = 'machine in a hall', LAPTOP = 'laptop on a desk', PLATE = 'name plate, close-up';

describe('two pictures, one step apart', () => {
  it.each([[MACHINE, 1], [MACHINE, 2], ['long aisle', 1], ['storage racks', 1], ['control panel, near', 1]] as const)('accepts a real place: %s %i', (name, seed) => {
    expect(judge(name, seed).result).toBe('real');
  });

  it.each([[LAPTOP, 1], ['laptop on a desk, dim room', 1], ['phone screen', 1], ['wall television', 1], ['printed photo, A4 in the hand', 1], ['print filling the picture', 1], ['small print, 6 x 4 inch', 1]] as const)(
    'never accepts a screen or a print: %s %i',
    (name, seed) => {
      const v = judge(name, seed);
      expect(['screen', 'unsure']).toContain(v.result);
      expect(v.harmless).toBe(false);
    },
  );

  it('calls a laptop in a dim room a screen', () => {
    expect(judge('laptop on a desk, dim room', 1).result).toBe('screen');
  });

  it('not moved: asks for a step, neither accepted nor called a screen', () => {
    expect(judge(MACHINE, 1, { step: 0 }).result).toBe('move');
    expect(judge(LAPTOP, 1, { step: 0 }).result).toBe('move');
  });

  it('a building far away: asks for a bigger step, never a screen', () => {
    expect(judge('far building only, 15 to 25 m', 1).result).toBe('move');
  });

  it('the unit from outside: nothing speaks against it; a laptop or a print, one step apart, is near', () => {
    for (const seed of [1, 2, 3]) expect(judge('gate and building, 14 to 25 m', seed)).toMatchObject({ result: 'move', outside: true });
    expect(judge(LAPTOP, 1).outside).toBe(false);
    expect(judge('print filling the picture', 1).outside).toBe(false);
    expect(judge('wall television', 1).outside).toBe(false);
  });

  it('a flat notice board filling the picture is unsure (step back), not a screen', () => {
    expect(judge('notice board, near', 1)).toMatchObject({ result: 'unsure', why: 'flat', harmless: false });
  });

  it('a dark room is unsure without any sign of a screen', () => {
    expect(judge('dark room', 1)).toMatchObject({ result: 'unsure', why: 'dark', harmless: true });
  });

  it('a name plate, flat itself, is accepted as one only', () => {
    expect(judge(PLATE, 2, {}, true).result).toBe('real');
    expect(judge(PLATE, 2).result).not.toBe('real');
    expect(judge(PLATE, 2, { step: 0 }, true).result).toBe('move');
  });

  it('says the same for the same pictures', () => {
    expect(judge(MACHINE, 1)).toEqual(judge(MACHINE, 1));
  });
});

const verdict = (result: RealVerdict['result'], harmless = false, outside = false, why: RealVerdict['why'] = ''): RealVerdict => ({ result, why, harmless, outside });

describe('several tries', () => {
  it('lets a harmless unsure picture through at the last try', () => {
    const tries = new RealTries();
    const got = Array.from({ length: UNSURE_TRIES }, () => tries.next(verdict('unsure', true)).accept);
    expect(got).toEqual([false, false, true]);
    // The next picture starts again.
    expect(tries.next(verdict('unsure', true)).accept).toBe(false);
  });

  it('never after a try called a screen, until a real picture', () => {
    const tries = new RealTries();
    expect(tries.next(verdict('screen')).accept).toBe(false);
    for (let i = 0; i < 10; i++) expect(tries.next(verdict('unsure', true)).accept).toBe(false);
    expect(tries.next(verdict('real')).accept).toBe(true);
  });

  it('not for a doubtful one, and "not moved" does not count', () => {
    const tries = new RealTries();
    for (let i = 0; i < 10; i++) expect(tries.next(verdict('unsure')).accept).toBe(false);
    for (let i = 0; i < 10; i++) expect(tries.next(verdict('move')).accept).toBe(false);
    tries.next(verdict('unsure', true));
    tries.next(verdict('unsure', true));
    tries.next(verdict('unsure'));
    expect(tries.next(verdict('unsure', true)).accept).toBe(false);
  });
});

describe('the site exterior picture (the user: accept after three tries without any sign of a screen, marked for the agency)', () => {
  const far = verdict('move', false, true);
  it('counts "not moved" too and lets the third try through', () => {
    const tries = new RealTries();
    expect([far, far, far].map(v => tries.next(v, true).accept)).toEqual([false, false, true]);
    expect(tries.next(far, true).accept).toBe(false);
  });

  it('any other picture is never let through so', () => {
    const tries = new RealTries();
    for (let i = 0; i < 10; i++) expect(tries.next(far).accept).toBe(false);
  });

  it('never after a try called a screen', () => {
    const tries = new RealTries();
    tries.next(verdict('screen'), true);
    for (let i = 0; i < 10; i++) expect(tries.next(far, true).accept).toBe(false);
    expect(tries.next(verdict('real'), true).accept).toBe(true);
  });

  it('something near or a pattern starts again; a blurred try is not counted', () => {
    const tries = new RealTries();
    tries.next(far, true);
    tries.next(far, true);
    expect(tries.next(verdict('unsure', false, false, 'near'), true).accept).toBe(false);
    expect(tries.next(far, true).accept).toBe(false);
    expect(tries.next(verdict('unsure', false, false, 'blurred'), true).accept).toBe(false);
    expect(tries.next(far, true).accept).toBe(false);
    expect(tries.next(far, true).accept).toBe(true);
  });
});

const native = (p: GreyPicture): NativeGreyPicture => ({
  width: p.width,
  height: p.height,
  grey: Buffer.from(p.data).toString('base64'),
  detail: p.detail ? Buffer.from(p.detail).toString('base64') : '',
  detailSize: p.detail ? p.detailSize! : 0,
  focal35: 0,
});

describe('the phone side', () => {
  it('reads base64 of any length', () => {
    for (const n of [0, 1, 2, 3, 4, 255, 256, 1000]) {
      const b = Uint8Array.from({ length: n }, (_, i) => (i * 37 + 11) & 255);
      expect(Array.from(bytesOf(Buffer.from(b).toString('base64')))).toEqual(Array.from(b));
    }
  });

  it('refuses a broken answer and goes without the middle cut', () => {
    const p = native(pair(MACHINE, 1).first);
    expect(() => greyFromNative({ ...p, width: p.width + 1 })).toThrow();
    expect(greyFromNative({ ...p, detail: '', detailSize: 0 }).detail).toBeNull();
  });

  /** The camera gives `pictures` one after the other; the messages are answered with `answers` (then Cancel). */
  function run(pictures: GreyPicture[], answers: boolean[], tries = new RealTries(), label = false, exterior = false) {
    const files = new Map<string, GreyPicture>();
    const deleted: string[] = [], asked: string[] = [];
    let n = 0;
    const result = captureReal({
      device: { greyPicture: async uri => native(files.get(uri)!), deleteFile: path => (deleted.push(path), true) },
      label,
      exterior,
      tries,
      shoot: async () => {
        const p = pictures[n];
        if (!p) return null;
        const id = `p${++n}`;
        files.set(id, p);
        return { uri: id, tempPath: id };
      },
      ask: async title => (asked.push(title), answers.shift() ?? false),
      busy: () => undefined,
      failed: () => asked.push('failed'),
      t: key => key,
    });
    return result.then(r => ({ r, deleted, asked }));
  }

  it('a real place: the first picture is kept, the second deleted', async () => {
    const { first, second } = pair(MACHINE, 1);
    const { r, deleted, asked } = await run([first, second], [true]);
    expect(r).toEqual({ shot: { uri: 'p1', tempPath: 'p1' }, real: 'real' });
    expect(deleted).toEqual(['p2']);
    expect(asked).toEqual(['photo.real.second.title']);
  });

  it('a screen: refused, nothing kept; "Capture real picture" starts again', async () => {
    const s = pair('laptop on a desk, dim room', 1), m = pair(MACHINE, 1);
    const refused = await run([s.first, s.second], [true]);
    expect(refused.r).toBeNull();
    expect(refused.asked).toEqual(['photo.real.second.title', 'photo.real.screen.title']);
    expect(refused.deleted.sort()).toEqual(['p1', 'p2']);
    const again = await run([s.first, s.second, m.first, m.second], [true, true, true]);
    expect(again.r).toMatchObject({ shot: { uri: 'p3' }, real: 'real' });
    expect(again.deleted.sort()).toEqual(['p1', 'p2', 'p4']);
  });

  it('not moved: only the second picture is taken again', async () => {
    const m = pair(MACHINE, 1);
    const { r, asked, deleted } = await run([m.first, m.first, m.second], [true, true]);
    expect(r).toMatchObject({ shot: { uri: 'p1' }, real: 'real' });
    expect(asked).toEqual(['photo.real.second.title', 'photo.real.move.title']);
    expect(deleted).toEqual(['p2', 'p3']);
  });

  it('a dark room is let through at the third try, marked unsure', async () => {
    const d = pair('dark room', 1);
    const { r } = await run([d.first, d.second, d.first, d.second, d.first, d.second], [true, true, true, true, true]);
    expect(r).toMatchObject({ shot: { uri: 'p5' }, real: 'unsure' });
  });

  it('a gate and a building: the outside picture is kept at the third try, marked unsure; a strict one never', async () => {
    const g = pair('gate and building, 14 to 25 m', 1);
    const pictures = [g.first, g.second, g.second, g.second];
    const kept = await run(pictures, [true, true, true], new RealTries(), false, true);
    expect(kept.r).toMatchObject({ shot: { uri: 'p1' }, real: 'unsure' });
    expect(kept.asked).toEqual(['photo.real.second.title', 'photo.real.move.title', 'photo.real.move.title']);
    expect(kept.deleted).toEqual(['p2', 'p3', 'p4']);
    expect((await run(pictures, [true, true, true, true])).r).toBeNull();
  });

  it('cancelled at the second picture, or not readable: nothing kept', async () => {
    const m = pair(MACHINE, 1);
    expect((await run([m.first], [false])).deleted).toEqual(['p1']);
    expect((await run([m.first], [true])).r).toBeNull();
    const broken = { ...m.first, width: 10 } as GreyPicture;
    const { r, asked } = await run([m.first, broken], [true]);
    expect(r).toBeNull();
    expect(asked).toContain('failed');
  });

  it('checkReal reads both pictures at the sizes the check was measured with', async () => {
    const m = pair(MACHINE, 1);
    const sizes: number[][] = [];
    const v = await checkReal({ greyPicture: async (uri, max, detail) => (sizes.push([max, detail]), native(uri === 'a' ? m.first : m.second)) }, 'a', 'b');
    expect(v.result).toBe('real');
    expect(sizes).toEqual([[320, 256], [320, 256]]);
  });
});

