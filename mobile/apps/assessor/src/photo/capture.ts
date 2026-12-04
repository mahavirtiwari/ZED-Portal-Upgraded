import { useCallback } from 'react';
import { ensureCameraPermission, findCurrentLocation, formatDate, isRequestBusy, PHOTO_TIMESTAMP_PATTERN, usePhotoCapture, useUi, zedDevice, type Coordinates } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';

/** Kept for checkAutoTime (screens/common.ts), whose caller has no texts; the photo screens use autoTime.notAutomatic. */
export const TIME_NOT_AUTOMATIC = 'Your Date and Time settings are not set to Automatic Time zone. Please change and continue.';

/**
 * The newer photo screens (basic information, attendance): PhotoCaptureHelper + LocationCaptureHelper, the MSME
 * pipeline (1080 px, file in filesDir, base64 in photos_table). Photo ids are the assessor ID + millis
 * (Utils.getId(saId)), the owner ZED ID + assessor ID.
 */
export function useSaPhotoCapture() {
  const app = useSa();
  const t = useT();
  return usePhotoCapture({
    store: app.photos,
    loginId: app.saId,
    associatedId: app.zedId + app.saId,
    failedLocationMessage: t('photo.failedLocation'),
  });
}

/** BaseActivity.getCurrentTimeStamp("") (the date of PhotoInformation.timeStamp). */
export const currentTimeStamp = () => formatDate(new Date(), PHOTO_TIMESTAMP_PATTERN);

export type InlinePhoto = { base64: string; timeStamp: string; coords: Coordinates | null };

/**
 * The older photo screens (meetings, selfie, evidence, site photos): their own location dialogs (GPS off -> "Please
 * Enable GPS/Location services" OK; "Attempting to find your location"; "Location obtained successfully"; failure
 * -> "Failed to get your location" with "Try Again"), then the camera, then BaseActivity.displayImageWithUri +
 * getBitmapString: 1280 px, stamped, base64 kept in the app's JSON; the camera's file is deleted.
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
      ui.showLoading(t('photo.attemptingLocation'));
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
        ui.alert(null, t('photo.failedLocation'), [{ text: t('photo.tryAgain'), onPress: () => resolve(true), style: 'cancel' }], true, () => resolve(false)),
      );
      if (!retry) return null;
    }
  }, [ui, options, t]);

  /** startCamera + the result handler. `coords` given: the camera opens at once (site tour reuses the last fix). */
  const capture = useCallback(
    async (opts: { front?: boolean; coords?: Coordinates | null; locate?: boolean } = {}): Promise<InlinePhoto | null> => {
      let coords = opts.coords ?? null;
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
      // getCurrentTimeStamp shows this (and goes on) when the time is not automatic.
      if (!device.isAutoTimeEnabled()) ui.alert(null, t('autoTime.notAutomatic'), [{ text: t('autoTime.ok') }], false);
      ui.showLoading();
      try {
        const img = await device.processImageInline(shot.uri, coords?.latitude ?? null, coords?.longitude ?? null);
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
    [locate, ui, t],
  );

  return { capture, locate };
}
