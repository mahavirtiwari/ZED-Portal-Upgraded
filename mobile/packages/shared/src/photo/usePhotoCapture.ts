import { useCallback, useRef } from 'react';
import { useUi } from '../ui/UiHost';
import { zedDevice } from '../native';
import type { ResolvedText } from '../content/appTexts';
import { htmlToPlain } from '../ui/components/HtmlText';
import { CLOCK_TEXTS, phoneClockProblem, type ClockProblem } from '../device/phoneClock';
import { useSharedAppText } from '../content/AppTextsContext';
import type { PhotoStore } from '../db/photoStore';
import {
  ENABLE_GPS_MESSAGE,
  FINDING_LOCATION,
  findCurrentLocation,
  openLocationSettings,
  recentLocation,
  type Coordinates,
} from '../location/location';
import { isRequestBusy, PHOTO_SAVE_FAILED, pickSource, storeImage, storePdf, type PhotoSource } from './photoCapture';
import type { PhotoData } from './photoData';
import { captureReal, type RealMode } from './realCapture';
import type { RealTries } from './realPicture';

export type PhotoCaptureOptions = {
  store: PhotoStore;
  loginId: string | null;
  associatedId: string | null;
  /** Activities toasted "Finding your location...", dialog fragments showed a snackbar. */
  findingStyle?: 'toast' | 'snackbar';
  /** The app's R.string.failed_to_get_location (the site assessor app's is shorter than the MSME app's). */
  failedLocationMessage?: string;
  /** The largest PDF in MB; not set = 2 MB (2026-11-25: the ZED MSME app's incentive scheme documents take 5 MB). */
  maxPdfMb?: number;
};

export type RealCheck = { mode: Exclude<RealMode, false>; tries: RealTries; t: (key: string) => string };

export type Capturer = {
  /**
   * The legacy onAddClick flow: the location is fetched once per screen (latitude/longitude kept), then the camera,
   * gallery or PDF picker opens, then the image is stamped and stored. Resolves the new photo, or null.
   * `real` (camera only, 2026-12-30): a second picture is taken one step aside, and a picture of a screen or of a printed photo is refused
   * (realCapture.ts); the tries are the screen's, `t` gives the app's texts `photo.real.*`.
   */
  capture(source: PhotoSource, options?: { replacePhotoId?: string | null; askName?: () => Promise<string | null>; real?: RealCheck }): Promise<PhotoData | null>;
  readonly coords: Coordinates | null;
};

/** The refusals of {@link phoneClockProblem} in the app's words (Admin → Texts); one that is switched off keeps the standard words. */
function useClockTexts(): Record<ClockProblem, string> {
  const words = (p: ClockProblem, text: ResolvedText) => (text ? htmlToPlain(text.html) : '') || CLOCK_TEXTS[p].text;
  return {
    auto: words('auto', useSharedAppText(CLOCK_TEXTS.auto.key, CLOCK_TEXTS.auto.text)),
    zone: words('zone', useSharedAppText(CLOCK_TEXTS.zone.key, CLOCK_TEXTS.zone.text)),
    wrong: words('wrong', useSharedAppText(CLOCK_TEXTS.wrong.key, CLOCK_TEXTS.wrong.text)),
  };
}

export function usePhotoCapture(options: PhotoCaptureOptions): Capturer {
  const ui = useUi();
  const coordsRef = useRef<Coordinates | null>(null);
  const optionsRef = useRef(options);
  optionsRef.current = options;
  const clockTexts = useRef<Record<ClockProblem, string>>({ auto: '', zone: '', wrong: '' });
  clockTexts.current = useClockTexts();

  /**
   * LocationCaptureHelper.findCurrentLocation and its dialogs: GPS off -> "Alert / Please Enable GPS..." (OK opens the
   * settings); otherwise "Finding your location..." with the loading overlay, then the fix, or the failure dialog
   * with "Try Again". Resolves null when there is no location.
   */
  const locateWithFeedback = useCallback(async (): Promise<Coordinates | null> => {
    for (;;) {
      if (!zedDevice().isGpsEnabled()) {
        ui.alert('Alert', ENABLE_GPS_MESSAGE, [{ text: 'OK', onPress: openLocationSettings }], false);
        return null;
      }
      if (optionsRef.current.findingStyle === 'snackbar') ui.snackbar(FINDING_LOCATION);
      else ui.toast(FINDING_LOCATION, { long: true });
      ui.showLoading();
      let outcome;
      try {
        outcome = await findCurrentLocation();
      } finally {
        ui.hideLoading();
      }
      if (outcome.kind === 'ok') return outcome.coords;
      if (outcome.kind === 'gps-off') continue;
      if (outcome.kind === 'no-permission') {
        ui.showAlert('Location permission needed to access current location');
        return null;
      }
      const message = outcome.kind === 'failed' && optionsRef.current.failedLocationMessage ? optionsRef.current.failedLocationMessage : outcome.message;
      const retry = await new Promise<boolean>(resolve =>
        ui.alert(null, message, [{ text: 'Try Again', onPress: () => resolve(true), style: 'cancel' }], true, () => resolve(false)),
      );
      if (!retry) return null;
    }
  }, [ui]);

  /** 2026-12-30: says why no picture is taken while the phone's time can be wrong; the screen stays, to try again. */
  const clockRefused = useCallback(
    (problem: ClockProblem | null): boolean => {
      if (problem) ui.alert(null, clockTexts.current[problem], [{ text: 'Ok' }], false);
      return problem != null;
    },
    [ui],
  );

  const capture = useCallback<Capturer['capture']>(
    async (source, opts) => {
      if (clockRefused(phoneClockProblem())) return null;
      // 2026-12-30: a screen left open does not keep the place of an earlier picture.
      coordsRef.current = recentLocation(coordsRef.current);
      if (!coordsRef.current) {
        const coords = await locateWithFeedback();
        if (!coords) return null;
        coordsRef.current = coords;
      }
      let picked: Awaited<ReturnType<typeof pickSource>>;
      try {
        const real = source === 'camera' ? opts?.real : undefined;
        if (real) {
          const checked = await captureReal({
            device: zedDevice(),
            label: real.mode === 'label',
            exterior: real.mode === 'exterior',
            tries: real.tries,
            shoot: async () => {
              const taken = await pickSource('camera');
              if (!taken) return null;
              const shot = { uri: taken.uri, tempPath: taken.tempPath ?? '' };
              if (!clockRefused(phoneClockProblem())) return shot;
              if (shot.tempPath) zedDevice().deleteFile(shot.tempPath);
              return null;
            },
            ask: (title, message, button, cancel) =>
              new Promise<boolean>(resolve =>
                ui.alert(title, message, [{ text: cancel, style: 'cancel', onPress: () => resolve(false) }, { text: button, onPress: () => resolve(true) }], false),
              ),
            busy: text => (text == null ? ui.hideLoading() : ui.showLoading(text)),
            failed: () => ui.showAlert(PHOTO_SAVE_FAILED),
            t: real.t,
          });
          picked = checked && { uri: checked.shot.uri, tempPath: checked.shot.tempPath || null, size: 0 };
        } else picked = await pickSource(source);
      } catch (e) {
        // Fixed 2026-12-04: a camera that answered without a photo, or a picker that could not open, rejected out of
        // here unhandled and the screen showed nothing.
        if (!isRequestBusy(e)) ui.showAlert(PHOTO_SAVE_FAILED);
        return null;
      }
      if (!picked) return null;
      let name: string | null = null;
      if (opts?.askName) {
        name = await opts.askName();
        if (name == null || name.trim() === '') {
          if (picked.tempPath) zedDevice().deleteFile(picked.tempPath);
          return null;
        }
      }
      const o = optionsRef.current;
      const ctx = {
        store: o.store,
        loginId: o.loginId,
        associatedId: o.associatedId,
        coords: coordsRef.current,
        maxPdfMb: o.maxPdfMb,
      };
      ui.showLoading();
      try {
        const outcome =
          source === 'pdf'
            ? await storePdf(ctx, picked.uri, picked.size)
            : await storeImage(ctx, picked.uri, picked.tempPath, opts?.replacePhotoId ?? null);
        if (outcome.kind === 'added') {
          return name != null ? { ...outcome.photo, name } : outcome.photo;
        }
        if (outcome.kind === 'clock') clockRefused(outcome.problem);
        if (outcome.kind === 'error') {
          if (outcome.alert) ui.showAlert(outcome.message);
          else ui.snackbar(outcome.message);
        }
        return null;
      } catch {
        // a PDF that could not be copied: said, not rejected unhandled
        ui.showAlert(PHOTO_SAVE_FAILED);
        return null;
      } finally {
        ui.hideLoading();
      }
    },
    [clockRefused, locateWithFeedback, ui],
  );

  return {
    capture,
    get coords() {
      return coordsRef.current;
    },
  };
}
