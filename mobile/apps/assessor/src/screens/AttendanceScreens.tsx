import React, { useEffect, useState } from 'react';
import { Image, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  fileUri,
  findCurrentLocation,
  formatDate,
  isNetworkAvailable,
  isSuccess,
  removePhoto,
  useBackHandler,
  useNavigation,
  useRoute,
  useUi,
  type PhotoData,
} from '@zed/shared';
import { useSa } from '../app/context';
import type { FaceCheckResponse } from '../api';
import { useT, type T } from '../content/texts';
import {
  addEntry,
  anyPendingData,
  attendanceDays,
  formatDay,
  formatMinutes,
  formatTime,
  isAttendanceTakenToday,
  isLatestEntryLogin,
  lastLoginEntry,
  lastLogoutEntry,
  newAttendance,
  pairMinutes,
  timeOf,
  todayPairs,
  type AttendanceDay,
  type PunchPair,
} from '../attendance';
import { queueAttendance, submitAttendance } from '../flows/submissions';
import { useSaPhotoCapture } from '../photo/capture';
import { type Attendance } from '../models';
import { C, Card, GradientFill, HeroHeader, Page, SectionLabel, Sheet, Strip, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
import Svg, { Circle, Path } from 'react-native-svg';
import { base64Uri, geoText, SubmitButton, TimePlaceCard } from './MeetingScreens';

type Result = (ok: boolean) => void;

/** The design's clock icon (not in the kit). */
function ClockIcon({ size = 18, color = C.primary }: { size?: number; color?: string }) {
  return (
    <Svg width={size} height={size} viewBox="0 0 24 24">
      <Circle cx={12} cy={12} r={9} fill="none" stroke={color} strokeWidth={1.8} />
      <Path d="M12 7v5l3 2" fill="none" stroke={color} strokeWidth={1.8} strokeLinecap="round" strokeLinejoin="round" />
    </Svg>
  );
}

/** The image of an attendance selfie (stored file, or the base64 while it is still in memory). */
const selfieUri = (p: PhotoData | null | undefined): string | null => (p?.photoPath ? fileUri(p.photoPath) : p?.photo ? base64Uri(p.photo) : null);

/** "9:18 AM", with the day when it is not today. */
const when = (t: number) => (formatDay(t) === formatDay(Date.now()) ? formatTime(t) : `${formatTime(t)} · ${formatDay(t)}`);

/** "05 May 2026, 06:42 PM IST" (IST only when the phone is on India time). */
const nowText = (d = new Date()) => `${formatDate(d, 'dd MMM yyyy, hh:mm a')}${-d.getTimezoneOffset() === 330 ? ' IST' : ''}`;

const clock = (t: number) => formatDate(new Date(t), 'hh:mm a');
const clock24 = (t: number) => formatDate(new Date(t), 'HH:mm');
const longDay = (t: number) => formatDate(new Date(t), 'dd MMM yyyy');
const isTodayDate = (t: number) => longDay(t) === longDay(Date.now());

/** The hours of a day: closed pairs, and today's open pair until now. */
const dayMinutes = (d: AttendanceDay, now = Date.now()) => d.pairs.reduce((m, p) => m + pairMinutes(p, isTodayDate(d.date) ? now : undefined), 0);

/** The position found when a punch popup opens ("auto-detected"); the selfie's own geo-tag replaces it once taken. */
function useAutoLocation(active: boolean) {
  const [found, setFound] = useState<{ state: 'finding' | 'ok' | 'none'; geo: string | null }>({ state: 'finding', geo: null });
  useEffect(() => {
    if (!active) return;
    let live = true;
    setFound({ state: 'finding', geo: null });
    findCurrentLocation()
      .then(o => live && setFound(o.kind === 'ok' ? { state: 'ok', geo: geoText(o.coords.latitude, o.coords.longitude) } : { state: 'none', geo: null }))
      .catch(() => live && setFound({ state: 'none', geo: null }));
    return () => {
      live = false;
    };
  }, [active]);
  return found;
}

const placeText = (t: T, selfieGeo: string | null, found: { state: 'finding' | 'ok' | 'none'; geo: string | null }) =>
  selfieGeo
    ? t('punch.autoDetected', { Location: selfieGeo })
    : found.state === 'ok' && found.geo
      ? t('punch.autoDetected', { Location: found.geo })
      : found.state === 'finding'
        ? t('punch.findingLocation')
        : t('punch.locationWithSelfie');

/**
 * The selfie of one punch (PunchInFragment's PhotosField with one photo): capture, or retake (the old one is removed
 * like PhotosField's delete, then the new one is added). 2026-12-14 (the user: a photo of a screen was accepted): then the
 * second selfie with the head turned slightly is asked for at once (the server's liveness check); a new front selfie needs a
 * new turned one.
 */
function useSelfie() {
  const app = useSa();
  const ui = useUi();
  const t = useT();
  const capturer = useSaPhotoCapture();
  const [selfie, setSelfie] = useState<PhotoData | null>(null);
  const [turned, setTurned] = useState<PhotoData | null>(null);
  const takeTurned = async () => {
    const photo = await capturer.capture('selfie');
    if (!photo) return;
    setTurned(old => {
      if (old) removePhoto(app.photos, old).catch(() => undefined);
      return photo;
    });
  };
  const take = async () => {
    const photo = await capturer.capture('selfie');
    if (!photo) return;
    if (selfie) await removePhoto(app.photos, selfie);
    if (turned) await removePhoto(app.photos, turned).catch(() => undefined);
    setSelfie(photo);
    setTurned(null);
    ui.alert(t('punch.turn.title'), t('punch.turn.text'), [{ text: t('punch.turn.go'), onPress: () => void takeTurned() }], false);
  };
  /** Both selfies of the punch dropped (removed from the phone unless kept for the punch). */
  const clear = (remove: boolean) => {
    if (remove && selfie) removePhoto(app.photos, selfie).catch(() => undefined);
    if (remove && turned) removePhoto(app.photos, turned).catch(() => undefined);
    setSelfie(null);
    setTurned(null);
  };
  return { selfie, setSelfie, turned, take, takeTurned, clear };
}

/**
 * PunchInFragment.onDone: punch in, or out after a punch in, with the selfie; then the screen's saveData. 2026-12-04: with the
 * selfie number of the face check (left out when the app could not check it; the server checks every selfie on arrival).
 */
function usePunch(saveData: (a: Attendance) => Promise<void>) {
  const app = useSa();
  const ui = useUi();
  const t = useT();
  return async (selfie: PhotoData | null, turned: PhotoData | null, faceAttempts: number | undefined, onAdded?: () => void) => {
    if (!selfie) return ui.snackbar(t('punch.needSelfie'));
    const d = app.details!.attendanceData!;
    const a = newAttendance(selfie, isLatestEntryLogin(d) ? 'LOGOUT' : 'LOGIN');
    if (turned) a.turned = turned;
    if (faceAttempts) a.faceAttempts = faceAttempts;
    const error = addEntry(d, a, t);
    if (error) return ui.snackbar(error);
    onAdded?.();
    await saveData(a);
  };
}

/** AttendanceActivity ("Attendance"): punch in / out with a selfie, the record, pending entries. */
export function AttendanceScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const { params } = useRoute<{ onResult?: Result }>();
  const data = app.details!.attendanceData!;
  const lastIn = lastLoginEntry(data);
  const lastOut = lastLogoutEntry(data);
  const punchedIn = isLatestEntryLogin(data);
  const days = attendanceDays(data.attendanceList);
  const pairs = todayPairs(data);
  const selfie = useSelfie();
  // 2026-12-02: punch in and punch out both open the popup (07b): selfie, time and position in one step.
  const [popup, setPopup] = useState<null | 'LOGIN' | 'LOGOUT'>(null);
  const [openedAt, setOpenedAt] = useState(() => new Date());
  const [logDay, setLogDay] = useState<number | null>(null);
  const location = useAutoLocation(popup != null);
  // 2026-12-04 (the user): the selfies this punch has taken (the server's face check asks for a retake up to the Admin's number)
  // and the retake message of the last one.
  const [faceTries, setFaceTries] = useState(0);
  const [faceRetake, setFaceRetake] = useState<null | { kind: FaceRetakeKind; attempt: number; of: number }>(null);

  /** Cancel / close: a selfie taken for this punch is removed again. */
  const closePopup = () => {
    selfie.clear(true);
    setPopup(null);
    setFaceTries(0);
    setFaceRetake(null);
  };

  const openPopup = (type: 'LOGIN' | 'LOGOUT') => {
    selfie.clear(false);
    setFaceTries(0);
    setFaceRetake(null);
    setOpenedAt(new Date());
    setPopup(type);
  };

  // The punch popup (and the day log) close on back like the punch-in form it replaces.
  useBackHandler(() => {
    if (popup) {
      closePopup();
      return true;
    }
    if (logDay != null) {
      setLogDay(null);
      return true;
    }
    return false;
  });

  /** finish() with the result for the screen that opened Attendance. */
  const finish = (ok: boolean) => {
    nav.popTo('Attendance');
    nav.pop();
    params.onResult?.(ok);
  };

  /**
   * 2026-12-04 (punch reliability): a punch that could not be sent now (no answer, a timeout, a refusal) is kept for the sync queue
   * like an offline one, so every entry on the phone is sent or queued. When even that fails the entry is taken off again: the
   * sections unlock only on a punch kept on the phone.
   */
  const keep = async (a: Attendance): Promise<boolean> => {
    try {
      await queueAttendance(app, a);
      return true;
    } catch {
      const list = app.details!.attendanceData!.attendanceList;
      const i = list.indexOf(a);
      if (i >= 0 && !a.isSubmitted) list.splice(i, 1);
      await app.update().catch(() => undefined);
      return false;
    }
  };

  /** The punch not sent now: kept (the Admin's wording, never the raw error), or not saved at all. */
  const notSent = async (a: Attendance, pendingFlow: boolean, reason?: string | null) => {
    const kept = await keep(a);
    const text = kept ? t('attendance.queued') : t('attendance.notSaved');
    ui.alert(t('attendance.alertTitle'), reason ? `${reason}\n\n${text}` : text, [{ text: t('common.ok'), onPress: kept && !pendingFlow ? () => finish(false) : undefined }], false);
  };

  /** submitData + handleSubmissionResponse */
  const submit = async (a: Attendance, pendingFlow = false): Promise<boolean> => {
    const isLogout = a.attendanceType === 'LOGOUT';
    ui.showLoading();
    let r;
    try {
      r = await submitAttendance(app, a);
    } catch {
      ui.hideLoading();
      // Any failure (no answer, a timeout without a network error tag): the entry is kept and sent when it can be.
      await notSent(a, pendingFlow);
      return false;
    }
    ui.hideLoading();
    await app.update();
    if (!isSuccess(r)) {
      await notSent(a, pendingFlow, r.errorMessage);
      return false;
    }
    if (pendingFlow) return true;
    ui.alert(
      t('attendance.alertTitle'),
      t('attendance.submitted'),
      [
        {
          text: t('common.ok'),
          onPress: async () => {
            // handleLogoutForTechUpgradation: after the closing meeting, punching out ends the assessment on the phone.
            if (isLogout && app.details?.isCloseMeetingSubmitted) {
              await app.deleteAssessorData();
              nav.reset([{ name: 'Login' }]);
              return;
            }
            finish(true);
          },
        },
      ],
      false,
    );
    return true;
  };

  /** saveData (from the punch-in form). */
  const saveData = async (a: Attendance) => {
    await app.update();
    if (await isNetworkAvailable()) {
      await submit(a);
    } else {
      await queueAttendance(app, a);
      ui.alert(t('attendance.alertTitle'), t('attendance.offline'), [{ text: t('common.ok'), onPress: () => finish(false) }], false);
    }
  };

  const syncPending = async () => {
    for (;;) {
      const item = app.details!.attendanceData!.attendanceList.find(x => !x.isSubmitted);
      if (!item) break;
      if (!(await submit(item, true))) return;
    }
    if (!anyPendingData(app.details!.attendanceData!)) ui.snackbar(t('attendance.synced'));
  };

  const punch = usePunch(saveData);

  /** 2026-12-04: the selfie checked on the server before the punch; null offline or without an answer (the punch goes on). */
  const checkFace = async (shot: PhotoData, second: PhotoData, attempt: number): Promise<FaceCheckResponse | null> => {
    if (!(await isNetworkAvailable())) return null;
    ui.showLoading();
    try {
      const r = await app.api.checkFace(shot, second, app.saId, app.zedId, app.certificationType, attempt);
      return isSuccess(r) ? r : null;
    } catch {
      return null;
    } finally {
      ui.hideLoading();
    }
  };

  // "Punch in & submit" / "Punch out & submit": the selfie and the time in one step, with the form's rules (one punch in
  // a day, automatic time, location); the type follows the record (in after an out, out after an in). 2026-12-04: the selfie
  // is first matched with the registered photo; a mismatch (or no clear face) clears it and asks for a retake until the
  // Admin's number of selfies, then the punch is recorded anyway (the server flags it for the Admin).
  const done = async () => {
    const shot = selfie.selfie;
    if (!shot) return ui.snackbar(t('punch.needSelfie'));
    const second = selfie.turned;
    if (!second) return ui.snackbar(t('punch.turnRequired'));
    const attempt = faceTries + 1;
    const check = await checkFace(shot, second, attempt);
    if (check?.retake) {
      setFaceTries(attempt);
      setFaceRetake({ kind: retakeKind(check.faceStatus), attempt: attempt + 1, of: Math.max(check.attemptsAllowed ?? 0, attempt + 1) });
      selfie.clear(true);
      return;
    }
    await punch(shot, second, check || faceTries > 0 ? attempt : undefined, () => {
      selfie.clear(false);
      setPopup(null);
      setFaceTries(0);
      setFaceRetake(null);
    });
  };

  // The selfie card (read-only): today's punch-in selfie, once punched in.
  const shownIn = lastIn && (punchedIn || isTodayDate(timeOf(lastIn))) ? lastIn : null;
  const shown = shownIn?.selfie ?? null;
  const shownUri = selfieUri(shown);
  const shownGeo = geoText(shown?.latitude, shown?.longitude);
  const shownAt = shownIn ? formatTime(timeOf(shownIn)) : '';
  const todayMinutes = pairs.reduce((m, p) => m + pairMinutes(p, Date.now()), 0);
  const shownDay = logDay != null ? days.find(d => d.date === logDay) ?? null : null;

  // 22: the day is open for attendance; a punch-in left open on an earlier day must be closed first.
  const status =
    punchedIn && !isAttendanceTakenToday(data)
      ? { tone: 'warning' as const, icon: 'info' as const, title: t('attendance.earlierDay.title'), text: t('attendance.earlierDay.text') }
      : { tone: 'success' as const, icon: 'check' as const, title: t('attendance.unlocked.title'), text: t('attendance.unlocked.text') };

  return (
    <Page testID="attendance">
      <HeroHeader title={t('attendance.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <Strip tone={status.tone} icon={status.icon} title={status.title} text={status.text} />

        {shownIn ? (
          <Card>
            <SectionLabel label={t('attendance.selfie.label')} style={{ marginTop: 0 }} />
            <View style={styles.selfieWrap} testID="attendance-selfie">
              {shownUri ? (
                <View style={styles.selfieRing}>
                  <Image source={{ uri: shownUri }} style={styles.selfieImage} resizeMode="cover" testID="attendance-selfie-image" />
                </View>
              ) : (
                <View style={styles.selfieEmpty}>
                  <ZIcon name="camera" size={32} color={C.primary} />
                </View>
              )}
              <View style={styles.capturedChip}>
                <ZIcon name="check" size={16} color={C.success} />
                <Text style={styles.capturedText}>{shownAt ? t('attendance.selfie.capturedAt', { Time: shownAt }) : t('attendance.selfie.captured')}</Text>
              </View>
            </View>
            {shownGeo ? (
              <View style={styles.geoBox}>
                <ZIcon name="map-pin" size={13} color={C.primaryDark} />
                <Text style={styles.geoText}>
                  {shownGeo}
                </Text>
              </View>
            ) : null}
          </Card>
        ) : null}

        <Card>
          <SectionLabel label={t('attendance.today', { Date: formatDate(new Date(), 'dd MMM yyyy') })} style={{ marginTop: 0 }} />
          <View style={styles.punchRow}>
            {punchedIn ? (
              // 2026-12-02: once punched in, the Punch-in tile is greyed out (done) and Punch-out is the highlighted one.
              <View style={[styles.punchTile, styles.tileLocked]} testID="punch-in-done" accessibilityState={{ disabled: true }}>
                <Text style={[styles.punchTitle, { color: C.tMuted }]}>{t('attendance.punchIn')}</Text>
                <Text style={styles.punchSub} testID="punch-in-value">
                  {lastIn ? when(timeOf(lastIn)) : '--:--'}
                </Text>
              </View>
            ) : (
              <Pressable style={({ pressed }) => [styles.punchTile, styles.tileFilled, pressed && { opacity: 0.85 }]} onPress={() => openPopup('LOGIN')} testID="punch-in">
                <GradientFill />
                <Text style={[styles.punchTitle, { color: C.tInverse }]}>{t('attendance.punchIn')}</Text>
                <Text style={[styles.punchSub, { color: C.heroSubText }]} testID="punch-in-value">
                  {t('attendance.punchInTap')}
                </Text>
              </Pressable>
            )}
            {punchedIn ? (
              <Pressable
                style={({ pressed }) => [styles.punchTile, styles.tileFilled, pressed && { opacity: 0.85 }]}
                onPress={() => openPopup('LOGOUT')}
                testID="punch-out"
              >
                <GradientFill />
                <Text style={[styles.punchTitle, { color: C.tInverse }]}>{t('attendance.punchOut')}</Text>
                <Text style={[styles.punchSub, { color: C.heroSubText }]} testID="punch-out-value">
                  {t('attendance.punchOutTap')}
                </Text>
              </Pressable>
            ) : (
              <View style={[styles.punchTile, styles.tileLocked]}>
                <Text style={[styles.punchTitle, { color: C.tMuted }]}>{t('attendance.punchOut')}</Text>
                <Text style={styles.punchSub} testID="punch-out-value">
                  {lastOut ? when(timeOf(lastOut)) : t('attendance.punchOutLocked')}
                </Text>
              </View>
            )}
          </View>
          <View style={styles.divider} />
          {pairs.length > 1 ? (
            <View style={{ marginBottom: 8 }}>
              <SectionLabel label={t('attendance.pairs', { Count: pairs.length })} style={{ marginTop: 0 }} />
              {pairs.map((p, i) => (
                <PairRow key={i} pair={p} index={i} />
              ))}
            </View>
          ) : null}
          <Text style={[z.sub, pairs.length === 0 && { color: C.tMuted }]} testID="working-hours">
            {t('attendance.workingHours', { Hours: pairs.length > 0 ? formatMinutes(todayMinutes) : '—' })}
          </Text>
        </Card>

        {days.length > 0 ? (
          <Card>
            <SectionLabel label={t('attendance.log.title')} style={{ marginTop: 0 }} />
            <AttendanceTable days={days} onOpen={d => setLogDay(d.date)} />
          </Card>
        ) : null}
        {days.length > 0 ? <DaysAttended count={days.length} /> : null}

        {anyPendingData(data) ? (
          <View style={styles.pending}>
            <Strip tone="warning" icon="sync" title={t('attendance.pending.title')} text={t('attendance.pending.text')} />
            <ZButton title={t('attendance.pending.sync')} variant="outline" icon="sync" onPress={syncPending} testID="attendance-sync" />
          </View>
        ) : null}
        <Text style={styles.footnote}>{t('attendance.footnote')}</Text>
      </ZScroll>

      {popup ? (
        <Sheet testID="punch-sheet">
          <PunchHeader
            title={popup === 'LOGOUT' ? t('punch.out.title') : t('punch.in.title')}
            sub={popup === 'LOGOUT' ? t('punch.out.hint') : t('punch.in.hint')}
            onClose={closePopup}
          />
          {/* 2026-12-15 (the user: "Full screen is not visible. Check the bottom button"): with the head-turned selfie the popup is
              taller than the phone; the middle scrolls, the title and the buttons stay in view. */}
          <ScrollView style={styles.punchScroll} keyboardShouldPersistTaps="handled" testID="punch-scroll">
          <TimePlaceCard time={nowText(openedAt)} place={placeText(t, geoText(selfie.selfie?.latitude, selfie.selfie?.longitude), location)} />
          <PunchSelfie uri={selfieUri(selfie.selfie)} onPress={selfie.take} testID="punch-selfie" />
          {selfie.selfie ? <TurnedSelfie taken={!!selfie.turned} onPress={() => void selfie.takeTurned()} /> : null}
          {faceRetake ? (
            <View style={styles.faceRetake} testID="punch-face-retake">
              <Strip
                tone="warning"
                icon="camera"
                title={t(`punch.face.${faceRetake.kind}Title`)}
                text={t(`punch.face.${faceRetake.kind}`, { Attempt: faceRetake.attempt, Attempts: faceRetake.of })}
              />
            </View>
          ) : null}
          <Text style={[z.muted, styles.faceNote]} testID="punch-face-note">{t('punch.faceNote')}</Text>
          </ScrollView>
          <View style={styles.sheetButtons}>
            <ZButton title={t('common.cancel')} variant="ghost" onPress={closePopup} style={styles.cancel} testID="punch-cancel" />
            <SubmitButton
              title={popup === 'LOGOUT' ? t('punch.out.submit') : t('punch.in.submit')}
              ready={!!selfie.selfie && !!selfie.turned}
              onPress={done}
              style={{ flex: 64, marginLeft: 12 }}
              testID="punch-done"
            />
          </View>
        </Sheet>
      ) : null}

      {shownDay ? <DayLogSheet day={shownDay} index={days.indexOf(shownDay)} onClose={() => setLogDay(null)} /> : null}
    </Page>
  );
}

/** The popup's heading (07b): "ATTENDANCE", the title, the hint and a round close button. */
function PunchHeader({ title, sub, onClose }: { title: string; sub: string; onClose?: () => void }) {
  const t = useT();
  return (
    <View style={styles.punchHead}>
      <View style={z.rowBetween}>
        <Text style={styles.caps}>{t('punch.overline')}</Text>
        {onClose ? (
          <Pressable style={styles.close} onPress={onClose} hitSlop={8} accessibilityLabel="Close" testID="punch-close">
            <ZIcon name="close" size={14} color={C.tSecondary} />
          </Pressable>
        ) : null}
      </View>
      <Text style={z.h1}>{title}</Text>
      <Text style={[z.muted, { marginTop: 4 }]}>{sub}</Text>
    </View>
  );
}

/**
 * The popup's selfie box (07b, tidied 2026-12-02): one camera icon (the photo tile, which also captures), the state and
 * geo-tag line, and one dark filled button in the middle: Capture, then Retake under the photo.
 */
/** The retake message of a face check: mismatch, unclear (no face, more than one) or (2026-12-14) not a live photo. */
type FaceRetakeKind = 'mismatch' | 'unclear' | 'notLive';

export function retakeKind(status: FaceCheckResponse['faceStatus']): FaceRetakeKind {
  return status === 'Mismatch' ? 'mismatch' : status === 'NotLive' ? 'notLive' : 'unclear';
}

/**
 * 2026-12-14 (the user: "Only the original picture captured from the camera ... not a computer or any screen"): under the selfie,
 * the second selfie with the head turned slightly: a live face turns, a picture held up to the camera cannot.
 */
function TurnedSelfie({ taken, onPress }: { taken: boolean; onPress: () => void }) {
  const t = useT();
  return (
    <View style={styles.turnBox} testID="punch-turned-box">
      <View style={z.rowCenter}>
        <ZIcon name={taken ? 'check' : 'camera'} size={14} color={taken ? C.success : C.primaryText} strokeWidth={2.4} />
        <Text style={[styles.turnState, taken ? { color: C.success } : null]} testID="punch-turned-state">
          {taken ? t('punch.turn.taken') : t('punch.turn.needed')}
        </Text>
      </View>
      <Text style={[z.muted, styles.turnHint]}>{t('punch.turn.hint')}</Text>
      <Pressable style={({ pressed }) => [styles.shotButton, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID="punch-turned">
        <Text style={styles.shotButtonText}>{taken ? t('punch.turn.retake') : t('punch.turn.capture')}</Text>
      </Pressable>
    </View>
  );
}

export function PunchSelfie({ uri, onPress, testID }: { uri: string | null; onPress: () => void; testID?: string }) {
  const t = useT();
  return (
    <View style={styles.shotBox} testID={testID ? `${testID}-box` : undefined}>
      {uri ? (
        <Image source={{ uri }} style={styles.shotPhoto} resizeMode="cover" testID={testID ? `${testID}-image` : undefined} />
      ) : (
        <Pressable style={styles.shotTile} onPress={onPress} accessibilityLabel="Capture selfie" testID={testID ? `${testID}-tile` : undefined}>
          <ZIcon name="camera" size={28} color={C.primaryText} />
        </Pressable>
      )}
      <View style={[z.rowCenter, { marginTop: 10 }]}>
        {uri ? <ZIcon name="check" size={14} color={C.success} /> : null}
        <Text style={[styles.shotState, uri ? { color: C.success, marginLeft: 4 } : null]}>{uri ? t('punch.selfie.captured') : t('punch.selfie.required')}</Text>
      </View>
      <View style={[z.rowCenter, { marginTop: 4 }]}>
        <ZIcon name="map-pin" size={12} color={C.tMuted} />
        <Text style={[z.muted, { marginLeft: 4 }]}>{t('punch.selfie.geoTagged')}</Text>
      </View>
      <Pressable style={({ pressed }) => [styles.shotButton, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID={testID}>
        <Text style={styles.shotButtonText}>{uri ? t('punch.selfie.retake') : t('punch.selfie.capture')}</Text>
      </Pressable>
    </View>
  );
}

/** A row of today's punch pairs (the consultant's 03b, when a day has more than one): number, in > out, hours. */
function PairRow({ pair, index }: { pair: PunchPair; index: number }) {
  const t = useT();
  const ongoing = pair.inAt != null && pair.outAt == null;
  return (
    <View style={[styles.pairRow, ongoing && styles.pairRowOpen]} testID={`pair-${index + 1}`}>
      <View style={styles.pairNo}>
        <Text style={styles.pairNoText}>{String(index + 1)}</Text>
      </View>
      <Text style={styles.pairTime}>{pair.inAt != null ? clock(pair.inAt) : '—'}</Text>
      <ZIcon name="chevron-right" size={14} color={C.tMuted} />
      <Text style={[styles.pairTime, { marginLeft: 10 }]}>{pair.outAt != null ? clock(pair.outAt) : '—'}</Text>
      <Text style={[styles.pairHours, ongoing && { color: C.primaryText }]} testID={`pair-${index + 1}-hours`}>
        {ongoing ? t('attendance.pairOngoing') : pair.inAt != null ? formatMinutes(pairMinutes(pair)) : '—'}
      </Text>
    </View>
  );
}

/** The day-wise attendance table (22): day / date, first in, last out, hours, status (Present / Today). A row opens its day log. */
function AttendanceTable({ days, onOpen }: { days: AttendanceDay[]; onOpen: (d: AttendanceDay) => void }) {
  const t = useT();
  return (
    <View>
      <View style={[styles.tr, styles.thRow]}>
        {(['day', 'in', 'out', 'hours', 'status'] as const).map((h, i) => (
          <Text key={h} style={[styles.th, { flex: COLS[i] }]}>
            {t(`attendance.log.head.${h}`)}
          </Text>
        ))}
      </View>
      {days.map((d, index) => {
        const today = isTodayDate(d.date);
        return (
          <Pressable key={d.date} style={[styles.tr, index < days.length - 1 && styles.trDivider]} onPress={() => onOpen(d)} testID={`log-${index}`}>
            <View style={{ flex: COLS[0] }}>
              <Text style={styles.day}>{t('attendance.log.day', { Number: index + 1 })}</Text>
              <Text style={styles.date}>{longDay(d.date)}</Text>
            </View>
            <Text style={[styles.td, { flex: COLS[1] }]}>{d.firstIn != null ? clock24(d.firstIn) : '—'}</Text>
            <Text style={[styles.td, { flex: COLS[2] }]}>{!d.ongoing && d.lastOut != null ? clock24(d.lastOut) : '—'}</Text>
            <Text style={[styles.td, { flex: COLS[3] }]} testID={`log-${index}-hours`}>
              {formatMinutes(dayMinutes(d))}
            </Text>
            <View style={{ flex: COLS[4], alignItems: 'flex-start' }}>
              <Chip label={today ? t('attendance.log.statusToday') : t('attendance.log.statusPresent')} tone={today ? 'warning' : 'success'} testID={`log-${index}-status`} />
            </View>
          </Pressable>
        );
      })}
    </View>
  );
}

const COLS = [1.5, 1.05, 1.05, 1.05, 1.1];

function Chip({ label, tone, outline, testID }: { label: string; tone: 'success' | 'primary' | 'warning'; outline?: boolean; testID?: string }) {
  const t = { success: { bg: C.successBg, fg: C.successText }, primary: { bg: C.primaryBg, fg: C.primaryText }, warning: { bg: C.warningBg, fg: C.warningText } }[tone];
  return (
    <View style={[styles.chip, { backgroundColor: t.bg }, outline && { borderColor: t.fg, borderWidth: 1 }]}>
      <Text style={[styles.chipText, { color: t.fg }]} testID={testID}>
        {label}
      </Text>
    </View>
  );
}

function DaysAttended({ count }: { count: number }) {
  const t = useT();
  return (
    <View style={styles.totals}>
      <Text style={styles.totalsLabel}>{t('attendance.daysAttended')}</Text>
      <Text style={styles.totalsValue} testID="days-attended">
        {String(count)}
      </Text>
    </View>
  );
}

/** The day log (no SA design: the consultant app's 03d): every punch pair of a day with its in, out and hours, and the total. */
function DayLogSheet({ day, index, onClose }: { day: AttendanceDay; index: number; onClose: () => void }) {
  const t = useT();
  const ongoing = day.pairs.filter(p => p.inAt != null && p.outAt == null).length;
  return (
    <Sheet testID="day-log-sheet">
      <View style={styles.logHead}>
        <View style={{ flex: 1 }}>
          <Text style={styles.caps}>{t('attendance.dayLog.overline')}</Text>
          <Text style={z.h1}>{t('attendance.dayLog.title', { Number: index + 1, Date: longDay(day.date) })}</Text>
        </View>
        <Pressable style={styles.close} onPress={onClose} hitSlop={8} accessibilityLabel="Close" testID="day-log-x">
          <ZIcon name="close" size={14} color={C.tSecondary} />
        </Pressable>
      </View>
      <View style={[z.rowBetween, styles.logHeadRow]}>
        <Text style={z.muted} testID="day-log-sub">
          {t(`attendance.dayLog.${ongoing ? 'pairsOngoing' : 'pairs'}.${day.pairs.length === 1 ? 'one' : 'other'}`, ongoing ? { Count: day.pairs.length, Ongoing: ongoing } : { Count: day.pairs.length })}
        </Text>
        <Text style={styles.logTotal} testID="day-log-total">
          {formatMinutes(day.minutes)}
        </Text>
      </View>
      <ZScroll style={{ maxHeight: 360 }}>
        {day.pairs.map((p, i) => {
          const open = p.inAt != null && p.outAt == null;
          return (
            <View key={i} style={[styles.logCard, open && styles.logCardOpen]} testID={`day-pair-${i + 1}`}>
              <View style={[z.rowBetween, styles.logCardHead]}>
                <View style={z.rowCenter}>
                  <View style={styles.pairNo}>
                    <Text style={styles.pairNoText}>{String(i + 1)}</Text>
                  </View>
                  <Text style={styles.logPairTitle}>{t('attendance.dayLog.pairTitle', { Number: i + 1 })}</Text>
                </View>
                <Chip label={open ? t('attendance.dayLog.ongoing') : t('attendance.dayLog.closed')} tone={open ? 'primary' : 'success'} outline={open} />
              </View>
              <View style={[z.rowCenter, { paddingTop: 10 }]}>
                <ClockIcon size={14} color={C.tMuted} />
                <Text style={[styles.logTime, { marginLeft: 6, width: 104 }]}>{t('attendance.dayLog.in', { Time: p.inAt != null ? clock(p.inAt) : '—' })}</Text>
                <Text style={[styles.logTime, !p.outAt && { color: C.tMuted, fontWeight: '400' }]}>{t('attendance.dayLog.out', { Time: p.outAt != null ? clock(p.outAt) : '—' })}</Text>
                <View style={{ marginLeft: 6 }}>
                  {p.outAt != null ? (
                    <View style={styles.tick}>
                      <ZIcon name="check" size={9} color={C.success} strokeWidth={2.6} />
                    </View>
                  ) : (
                    <ClockIcon size={12} color={C.primaryText} />
                  )}
                </View>
                <Text style={[styles.logHours, open && { color: C.primaryText }]}>{open ? t('attendance.dayLog.ongoing') : p.inAt != null ? formatMinutes(pairMinutes(p)) : '—'}</Text>
              </View>
            </View>
          );
        })}
        <View style={styles.dayTotal}>
          <Text style={styles.dayTotalLabel}>{t('attendance.dayLog.dayTotal')}</Text>
          <Text style={styles.dayTotalValue} testID="day-log-day-total">
            {day.ongoing ? t('attendance.dayLog.dayTotalOngoing', { Hours: formatMinutes(day.minutes) }) : formatMinutes(day.minutes)}
          </Text>
        </View>
      </ZScroll>
      <SubmitButton title={t('common.close')} ready onPress={onClose} style={{ marginTop: 20 }} testID="day-log-close" />
    </Sheet>
  );
}

const styles = StyleSheet.create({
  selfieWrap: { alignItems: 'center', paddingVertical: 8 },
  selfieRing: { width: 104, height: 104, borderRadius: 52, backgroundColor: C.successBg, alignItems: 'center', justifyContent: 'center' },
  selfieImage: { width: 94, height: 94, borderRadius: 47 },
  selfieEmpty: { width: 100, height: 100, borderRadius: 50, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  capturedChip: { flexDirection: 'row', alignItems: 'center', height: 26, borderRadius: 13, backgroundColor: C.successBg, paddingHorizontal: 10, marginTop: 12 },
  capturedText: { fontSize: 11, fontWeight: '700', color: C.success, marginLeft: 6 },
  geoBox: { flexDirection: 'row', alignItems: 'center', borderColor: C.border, borderWidth: 1, borderRadius: 8, paddingHorizontal: 8, paddingVertical: 5, marginTop: 8 },
  geoText: { flex: 1, fontSize: 11, color: C.tMuted, textAlign: 'center' },
  punchRow: { flexDirection: 'row', gap: 16, marginTop: 6 },
  punchTile: { flex: 1, height: 60, borderRadius: 12, alignItems: 'center', justifyContent: 'center' },
  tileFilled: { backgroundColor: C.primary, overflow: 'hidden' },
  tileLocked: { backgroundColor: C.muted },
  punchTitle: { fontSize: 14, fontWeight: '700' },
  punchSub: { fontSize: 11, color: C.tMuted, marginTop: 3 },
  divider: { height: 1, backgroundColor: C.divider, marginVertical: 14 },
  link: { fontSize: 12, fontWeight: '600', color: C.primary },
  tr: { flexDirection: 'row', alignItems: 'center', paddingVertical: 8 },
  thRow: { borderBottomColor: C.divider, borderBottomWidth: 1, paddingTop: 0 },
  trDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  th: { fontSize: 11, fontWeight: '700', color: C.tMuted, letterSpacing: 0.2 },
  td: { fontSize: 11, color: C.tSecondary },
  day: { fontSize: 12, fontWeight: '600', color: C.tPrimary },
  date: { fontSize: 11, color: C.tMuted, marginTop: 2 },
  totals: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', backgroundColor: C.primaryBg, borderRadius: 12, paddingHorizontal: 12, height: 48, marginTop: 4 },
  totalsLabel: { fontSize: 13, fontWeight: '600', color: C.tPrimary },
  totalsValue: { fontSize: 15, fontWeight: '700', color: C.primaryDark },
  pending: { marginTop: 16 },
  footnote: { fontSize: 11, color: C.tMuted, marginTop: 10 },
  cancel: { flex: 36, minHeight: 52, borderRadius: 12 },
  shotBox: { alignItems: 'center', borderColor: C.primary, borderWidth: 1, borderRadius: 12, paddingVertical: 16, paddingHorizontal: 12 },
  shotTile: { width: 72, height: 72, borderRadius: 36, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  shotPhoto: { width: 96, height: 116, borderRadius: 10, backgroundColor: C.tPrimary },
  shotState: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  /** The dark shade of the app colour (primaryText), white text: the one action of the box. */
  shotButton: { marginTop: 12, minWidth: 140, height: 40, paddingHorizontal: 24, borderRadius: 10, backgroundColor: C.primaryText, alignItems: 'center', justifyContent: 'center' },
  shotButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse },
  punchHead: { paddingHorizontal: 8, paddingBottom: 14, marginBottom: 14, borderBottomColor: C.divider, borderBottomWidth: 1 },
  caps: { fontSize: 11, fontWeight: '600', color: C.tMuted, letterSpacing: 0.5 },
  close: { width: 28, height: 28, borderRadius: 14, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  sheetButtons: { flexDirection: 'row', marginTop: 16 },
  punchScroll: { flexGrow: 0, flexShrink: 1 },
  faceRetake: { marginTop: 12 },
  turnBox: { marginTop: 12, padding: 12, borderRadius: 12, borderWidth: 1, borderColor: C.border, alignItems: 'center' },
  turnState: { marginLeft: 4, fontSize: 13, fontWeight: '700', color: C.primaryText },
  turnHint: { marginTop: 4, textAlign: 'center' },
  faceNote: { marginTop: 10, textAlign: 'center' },
  pairRow: { flexDirection: 'row', alignItems: 'center', borderColor: C.border, borderWidth: 1, borderRadius: 10, backgroundColor: C.surface, paddingHorizontal: 10, minHeight: 36, paddingVertical: 6, marginBottom: 6 },
  pairRowOpen: { backgroundColor: C.primaryBg, borderColor: C.primaryEdge },
  pairNo: { width: 20, height: 20, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 10 },
  pairNoText: { fontSize: 11, fontWeight: '700', color: C.primaryText },
  pairTime: { fontSize: 13, fontWeight: '600', color: C.tPrimary, marginRight: 10 },
  pairHours: { marginLeft: 'auto', fontSize: 12, fontWeight: '700', color: C.success },
  chip: { borderRadius: 10, paddingHorizontal: 8, paddingVertical: 3 },
  chipText: { fontSize: 11, fontWeight: '700' },
  tick: { width: 16, height: 16, borderRadius: 8, backgroundColor: C.successBg, alignItems: 'center', justifyContent: 'center' },
  logHead: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 14 },
  logHeadRow: { marginTop: -8, paddingBottom: 12, marginBottom: 12, borderBottomColor: C.divider, borderBottomWidth: 1 },
  logTotal: { fontSize: 17, fontWeight: '700', color: C.primaryText },
  logCard: { borderColor: C.border, borderWidth: 1, borderRadius: 12, padding: 12, marginBottom: 10, backgroundColor: C.surface },
  logCardOpen: { borderColor: C.primary, borderWidth: 1.5, backgroundColor: C.primaryBg },
  logCardHead: { paddingBottom: 10, borderBottomColor: C.divider, borderBottomWidth: 1 },
  logPairTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  logTime: { fontSize: 12, fontWeight: '600', color: C.tPrimary },
  logHours: { marginLeft: 'auto', fontSize: 12, fontWeight: '700', color: C.success },
  dayTotal: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', backgroundColor: C.successBg, borderRadius: 10, paddingHorizontal: 14, minHeight: 44, paddingVertical: 10, marginTop: 4 },
  dayTotalLabel: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  dayTotalValue: { fontSize: 13, fontWeight: '700', color: C.success },
});
