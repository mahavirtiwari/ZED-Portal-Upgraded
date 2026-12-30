import type { NativeCaptureResult, Spec } from '../native/NativeZedDevice';
import { greyFromNative, judgeReal, type RealTries, type RealVerdict } from './realPicture';

/**
 * 2026-12-30 (the user: "Block completely", "Please capture the real picture."): a picture is taken twice, the second one step
 * aside, and is taken over only when the two show a real place (realPicture.ts). A picture of a screen or of a printed photo is
 * never saved. `true`: any picture of a place or a machine; `'label'`: a close-up of a name plate, which is flat itself;
 * `'exterior'`: the unit from outside, let through at the third try without any sign of a screen (RealTries), for the agency to see.
 */
export type RealMode = boolean | 'label' | 'exterior';

/** `unsure`: let through after several tries without any sign of a screen (a dark store room, the unit from outside). */
export type RealPicture = { shot: NativeCaptureResult; real: 'real' | 'unsure' };

/** Longer side of the grey picture and the square cut of the middle (a power of 2), in pixels. */
const GREY_SIZE = 320;
const DETAIL_SIZE = 256;

export async function checkReal(device: Pick<Spec, 'greyPicture'>, first: string, second: string, label = false): Promise<RealVerdict> {
  const a = greyFromNative(await device.greyPicture(first, GREY_SIZE, DETAIL_SIZE));
  const b = greyFromNative(await device.greyPicture(second, GREY_SIZE, DETAIL_SIZE));
  return judgeReal(a, b, label);
}

export type RealCaptureOptions = {
  device: Pick<Spec, 'greyPicture' | 'deleteFile'>;
  label: boolean;
  /** The site exterior picture. */
  exterior?: boolean;
  /** Kept by the screen, so that closing the message and starting again does not start a new count. */
  tries: RealTries;
  /** The camera with the app's own checks (clock); null when cancelled or refused, its message already shown. */
  shoot(): Promise<NativeCaptureResult | null>;
  /** A message with Cancel and `button`; false for Cancel. */
  ask(title: string, message: string, button: string, cancel: string): Promise<boolean>;
  /** The "please wait" of the check; null closes it. */
  busy(text: string | null): void;
  /** The picture could not be read. */
  failed(): void;
  /** The app's texts (keys `photo.real.*`). */
  t(key: string): string;
};

/** The picture to keep (the first of the two), or null: nothing is kept and the camera's files are deleted. */
export async function captureReal(o: RealCaptureOptions): Promise<RealPicture | null> {
  const { t } = o;
  const drop = (s: NativeCaptureResult | null) => {
    if (s?.tempPath) o.device.deleteFile(s.tempPath);
  };
  let first: NativeCaptureResult | null = null;
  let kept = false;
  try {
    // The message before the second picture; after "not moved" it says so.
    let ask = { title: t('photo.real.second.title'), text: t(o.label ? 'photo.real.second.label' : 'photo.real.second.text'), button: t('photo.real.second.button') };
    const start = ask;
    for (;;) {
      if (!first) {
        first = await o.shoot();
        if (!first) return null;
        ask = start;
      }
      if (!(await o.ask(ask.title, ask.text, ask.button, t('photo.real.cancel')))) return null;
      const second = await o.shoot();
      if (!second) return null;
      let v;
      o.busy(t('photo.real.checking'));
      try {
        // A moment for the message to be drawn: the check itself keeps the screen busy for about a second.
        await new Promise<void>(resolve => setTimeout(resolve, 50));
        v = o.tries.next(await checkReal(o.device, first.uri, second.uri, o.label), o.exterior);
      } catch {
        o.failed();
        return null;
      } finally {
        drop(second);
        o.busy(null);
      }
      if (v.accept) {
        kept = true;
        return { shot: first, real: v.result === 'real' ? 'real' : 'unsure' };
      }
      if (v.result === 'move') {
        // The first picture stays; only the second is taken again, from further aside.
        ask = { title: t('photo.real.move.title'), text: t(o.label ? 'photo.real.move.label' : 'photo.real.move.text'), button: t('photo.real.second.button') };
        continue;
      }
      drop(first);
      first = null;
      const again =
        v.result === 'screen'
          ? await o.ask(t('photo.real.screen.title'), t('photo.real.screen.text'), t('photo.real.screen.button'), t('photo.real.cancel'))
          : await o.ask(t('photo.real.unsure.title'), t(`photo.real.unsure.${o.label && v.why === 'flat' ? 'label' : v.why}`), t('photo.real.unsure.button'), t('photo.real.cancel'));
      if (!again) return null;
    }
  } finally {
    if (!kept) drop(first);
  }
}
