import { useCallback, useRef } from 'react';
import { captureReal, ensureCameraPermission, findCurrentLocation, formatDate, isRequestBusy, PHOTO_TIMESTAMP_PATTERN, phoneClockProblem, RealTries, recentLocation, usePhotoCapture, useUi, zedDevice, type ClockProblem, type Coordinates, type NativeCaptureResult, type RealMode } from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';

/** Utils.getBitmapString of this app compressed at 100. */
const INLINE_JPEG_QUALITY = 100;

/**
 * The newer photo screens (attendance, training, the milestone sections, technology upgradation): PhotoCaptureHelper +
 * LocationCaptureHelper, the MSME pipeline (1080 px, file in filesDir, base64 in photos_table). Photo ids are the
 * consultant ID + millis (Utils.getId(saId)), the owner ZED ID + consultant ID.
 */
export function useSaPhotoCapture() {
  const app = useSa();
  const t = useT();
  return usePhotoCapture({
    store: app.photos,
    loginId: app.saId,
    associatedId: app.zedId + app.saId,
    failedLocationMessage: t('photo.locationFailed'),
  });
}

/** Why no picture is taken now (phoneClock.ts). */
export const clockText = (t: T, problem: ClockProblem): string =>
  problem === 'zone' ? t('autoTime.notIndian') : problem === 'wrong' ? t('autoTime.wrong') : t('autoTime.notAutomatic');

/** BaseActivity.getCurrentTimeStamp("") (the date of PhotoInformation.timeStamp). */
export const currentTimeStamp = () => formatDate(new Date(), PHOTO_TIMESTAMP_PATTERN);

export type InlinePhoto = {
  base64: string;
  timeStamp: string;
  coords: Coordinates | null;
  /** With `real` asked for: 'real', or 'unsure' when let through after several tries without any sign of a screen. */
  real?: 'real' | 'unsure';
};

/**
 * The older photo screens (meetings, site photos, site tour): their own location dialogs (GPS off -> "Please Enable
 * GPS/Location services" OK; "Attempting to find your location"; "Location obtained successfully"; no fix ->
 * "Try Again", 2026-12-30: it said "Location obtained" and kept 1.0, 1.0), then the camera, then BaseActivity.displayImageWithUri + getBitmapString: 1280 px, stamped, base64
 * (JPEG 100) kept in the app's JSON; the camera's file is deleted.
 */
export function useInlineCapture(options: { onConnectionFailure?: (message: string) => void } = {}) {
  const ui = useUi();
  const t = useT();

  /** getLocation(): resolves the fix, or null after the legacy dialogs. */
  const locate = useCallback(async (): Promise<Coordinates | null> => {
    for (;;) {
      if (!zedDevice().isGpsEnabled()) {
        await new Promise<void>(resolve => ui.alert(null, t('messages.enableGps'), [{ text: t('common.ok'), onPress: () => resolve() }], false));
        return null;
      }
      ui.showLoading(t('photo.locating'));
      let outcome;
      try {
        outcome = await findCurrentLocation();
      } finally {
        ui.hideLoading();
      }
      if (outcome.kind === 'ok') {
        ui.toast(t('photo.locationObtained'));
        return outcome.coords;
      }
      if (outcome.kind === 'gps-off') continue;
      if (outcome.kind === 'no-permission') {
        ui.showAlert(t('photo.locationPermission'));
        return null;
      }
      if (outcome.kind === 'connection-failure') {
        if (options.onConnectionFailure) options.onConnectionFailure(outcome.message);
        else ui.showAlert(outcome.message);
        return null;
      }
      const retry = await new Promise<boolean>(resolve =>
        ui.alert(null, t('photo.locationFailed'), [{ text: t('photo.tryAgain'), onPress: () => resolve(true), style: 'cancel' }], true, () => resolve(false)),
      );
      if (!retry) return null;
    }
  }, [ui, options, t]);

  /** 2026-12-30: no picture while the phone's time can be wrong (phoneClock.ts); it only warned and went on. */
  const clockRefused = useCallback((): boolean => {
    const problem = phoneClockProblem();
    if (problem) ui.alert(null, clockText(t, problem), [{ text: t('autoTime.ok') }], false);
    return problem != null;
  }, [ui, t]);

  /** The tries of this screen at a real picture (realPicture.ts). */
  const tries = useRef(new RealTries());

  /**
   * startCamera + the result handler. `coords` given: the camera opens at once (site tour reuses the last fix).
   * `real` (2026-12-30): a second picture is taken one step aside, and a picture of a screen or of a printed photo is refused
   * ("Please capture the real picture."): null as for Cancel, the message already shown. `'label'`: a name plate's close-up.
   * `'exterior'`: the unit from outside, let through at the third try (`real: 'unsure'`) when there is no sign of a screen.
   */
  const capture = useCallback(
    async (opts: { front?: boolean; coords?: Coordinates | null; locate?: boolean; real?: RealMode } = {}): Promise<InlinePhoto | null> => {
      if (clockRefused()) return null;
      let coords = recentLocation(opts.coords);
      if (!coords && opts.locate !== false) {
        coords = await locate();
        if (!coords) return null;
      }
      if (!(await ensureCameraPermission())) return null;
      const device = zedDevice();
      /** One picture of the camera; null when cancelled, failed or refused by the clock (its message shown). */
      const shoot = async (): Promise<NativeCaptureResult | null> => {
        let taken;
        try {
          taken = opts.front ? await device.capturePhotoFront() : await device.capturePhoto();
        } catch (e) {
          // Fixed 2026-12-04: a camera that answered without a photo rejected out of here unhandled (nothing shown).
          if (!isRequestBusy(e)) ui.showAlert(t('photo.processFailed'));
          return null;
        }
        if (!taken) return null;
        if (clockRefused()) {
          if (taken.tempPath) device.deleteFile(taken.tempPath);
          return null;
        }
        return taken;
      };
      let shot: NativeCaptureResult | null;
      let real: InlinePhoto['real'];
      if (opts.real) {
        const picture = await captureReal({
          device,
          label: opts.real === 'label',
          exterior: opts.real === 'exterior',
          tries: tries.current,
          shoot,
          ask: (title, message, button, cancel) =>
            new Promise<boolean>(resolve =>
              ui.alert(title, message, [{ text: cancel, style: 'cancel', onPress: () => resolve(false) }, { text: button, onPress: () => resolve(true) }], false),
            ),
          busy: text => (text == null ? ui.hideLoading() : ui.showLoading(text)),
          failed: () => ui.showAlert(t('photo.processFailed')),
          t,
        });
        shot = picture?.shot ?? null;
        real = picture?.real;
      } else shot = await shoot();
      if (!shot) return null;
      ui.showLoading();
      try {
        const img = await device.processImageInlineQuality(shot.uri, coords?.latitude ?? null, coords?.longitude ?? null, INLINE_JPEG_QUALITY);
        if (!img?.base64) throw new Error('empty photo');
        return { base64: img.base64, timeStamp: currentTimeStamp(), coords, ...(real ? { real } : null) };
      } catch {
        // Fixed 2026-12-04: a photo that could not be read or decoded was dropped without a word ("photos missing").
        ui.showAlert(t('photo.processFailed'));
        return null;
      } finally {
        if (shot.tempPath) device.deleteFile(shot.tempPath);
        ui.hideLoading();
      }
    },
    [clockRefused, locate, ui, t],
  );

  return { capture, locate };
}
