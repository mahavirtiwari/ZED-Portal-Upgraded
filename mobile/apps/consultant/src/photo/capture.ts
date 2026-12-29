import { useCallback } from 'react';
import { ensureCameraPermission, findCurrentLocation, formatDate, isRequestBusy, PHOTO_TIMESTAMP_PATTERN, phoneClockProblem, recentLocation, usePhotoCapture, useUi, zedDevice, type ClockProblem, type Coordinates } from '@zed/shared';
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

export type InlinePhoto = { base64: string; timeStamp: string; coords: Coordinates | null };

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

  /** startCamera + the result handler. `coords` given: the camera opens at once (site tour reuses the last fix). */
  const capture = useCallback(
    async (opts: { front?: boolean; coords?: Coordinates | null; locate?: boolean } = {}): Promise<InlinePhoto | null> => {
      if (clockRefused()) return null;
      let coords = recentLocation(opts.coords);
      if (!coords && opts.locate !== false) {
        coords = await locate();
        if (!coords) return null;
      }
      if (!(await ensureCameraPermission())) return null;
      const device = zedDevice();
      let shot;
      try {
        shot = opts.front ? await device.capturePhotoFront() : await device.capturePhoto();
      } catch (e) {
        // Fixed 2026-12-04: a camera that answered without a photo rejected out of here unhandled (nothing shown).
        if (!isRequestBusy(e)) ui.showAlert(t('photo.processFailed'));
        return null;
      }
      if (!shot) return null;
      if (clockRefused()) {
        if (shot.tempPath) device.deleteFile(shot.tempPath);
        return null;
      }
      ui.showLoading();
      try {
        const img = await device.processImageInlineQuality(shot.uri, coords?.latitude ?? null, coords?.longitude ?? null, INLINE_JPEG_QUALITY);
        if (!img?.base64) throw new Error('empty photo');
        return { base64: img.base64, timeStamp: currentTimeStamp(), coords };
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
