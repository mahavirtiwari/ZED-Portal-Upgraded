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
import {
  addEntry,
  attendanceDays,
  formatMinutes,
  isEarlyPunchOut,
  newAttendance,
  nextPunch,
  openPairToday,
  pairMinutes,
  timeOf,
  todayPairs,
  type AttendanceDay,
  type PunchPair,
} from '../attendance';
import { queueAttendance, submitAttendance } from '../flows/submissions';
import { useSaPhotoCapture } from '../photo/capture';
import { isFourthMilestone, type Attendance } from '../models';
import { useT, type T } from '../content/texts';
import { C, Card, GradientFill, HeroHeader, Page, SectionLabel, Sheet, Strip, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
import { base64Uri, ClockIcon, geoText, SubmitButton, TimePlaceCard } from './MeetingScreens';
import { saDateOf } from './common';

type Result = (ok: boolean) => void;

/** The image of an attendance selfie (stored file, or the base64 while it is still in memory). */
const selfieUri = (p: PhotoData | null | undefined): string | null => (p?.photoPath ? fileUri(p.photoPath) : p?.photo ? base64Uri(p.photo) : null);

/** "09:18 AM" (pairs, day log) and "09:05" (the milestone log's columns). */
const clock = (t: number) => formatDate(new Date(t), 'hh:mm a');
const clock24 = (t: number) => formatDate(new Date(t), 'HH:mm');
const longDay = (t: number) => formatDate(new Date(t), 'dd MMM yyyy');

/** "04 May 2026, 04:10 PM IST" (IST only when the phone is on India time). */
const punchTime = (d = new Date()) => `${formatDate(d, 'dd MMM yyyy, hh:mm a')}${-d.getTimezoneOffset() === 330 ? ' IST' : ''}`;

/** "18.5204° N, 73.8567° E" of a selfie's geo-tag, or null without one. */
export function degreesText(lat: string | number | null | undefined, long: string | number | null | undefined): string | null {
  const la = Number(lat);
  const lo = Number(long);
  if (lat == null || long == null || lat === '' || long === '' || Number.isNaN(la) || Number.isNaN(lo)) return null;
  return `${Math.abs(la).toFixed(4)}° ${la >= 0 ? 'N' : 'S'}, ${Math.abs(lo).toFixed(4)}° ${lo >= 0 ? 'E' : 'W'}`;
}

/** The milestone log's status of a day: present (every pair closed), in progress (today, a pair open), no punch-out. */
export function dayStatus(day: AttendanceDay, now = Date.now()): 'PRESENT' | 'IN PROGRESS' | 'NO PUNCH-OUT' {
  if (!day.ongoing) return 'PRESENT';
  return longDay(day.date) === longDay(now) ? 'IN PROGRESS' : 'NO PUNCH-OUT';
}

/** The day's hours: "5h 22m", with "+ ongoing" while a pair is open. */
const dayHours = (t: T, day: { minutes: number; ongoing: boolean }) => (day.ongoing ? t('attendance.hoursOngoing', { Hours: formatMinutes(day.minutes) }) : formatMinutes(day.minutes));

/** The milestone log's status chip in the Admin's wording (the status itself stays the code's value). */
const statusLabel = (t: T, status: ReturnType<typeof dayStatus>) =>
  status === 'PRESENT' ? t('attendance.log.status.present') : status === 'IN PROGRESS' ? t('attendance.log.status.inProgress') : t('attendance.log.status.noPunchOut');

/** "Milestone attendance log — 3 days" (technology upgradation in milestone 4). */
function logTitle(t: T, m4: boolean, count: number): string {
  if (count === 0) return m4 ? t('attendance.log.title.tu') : t('attendance.log.title.milestone');
  if (m4) return count === 1 ? t('attendance.log.titleDays.tu.one', { Count: count }) : t('attendance.log.titleDays.tu.other', { Count: count });
  return count === 1 ? t('attendance.log.titleDays.milestone.one', { Count: count }) : t('attendance.log.titleDays.milestone.other', { Count: count });
}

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

/**
 * AttendanceActivity ("Attendance", designs 03a-03f, locked 11f): the selfie of today's last punch, today's punch in /
 * out with several pairs a day, the milestone record by day, the day log. Every punch takes a geo-tagged selfie in its
 * popup; the time and position are taken by the phone. (No "Sync Pending Data" in this app: an entry saved offline is
 * sent by the sync queue.)
 */
export function AttendanceScreen() {
  const t = useT();
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  // 2026-12-07: autoPunchOut, sent right after the closing meeting / final submission reached the server (useSubmissionSuccess).
  const { params } = useRoute<{ onResult?: Result; autoPunchOut?: boolean }>();
  const capturer = useSaPhotoCapture();
  const details = app.details!;
  const data = details.attendanceData!;
  const m4 = isFourthMilestone(details);
  const [popup, setPopup] = useState<null | 'LOGIN' | 'LOGOUT'>(null);
  const [selfie, setSelfie] = useState<PhotoData | null>(null);
  const [openedAt, setOpenedAt] = useState(() => new Date());
  const [logDay, setLogDay] = useState<number | null>(null);
  const location = useAutoLocation(popup != null);
  // 2026-12-04 (the user): the selfies this punch has taken (the server's face check asks for a retake up to the Admin's number)
  // and the retake message of the last one.
  const [faceTries, setFaceTries] = useState(0);
  const [faceRetake, setFaceRetake] = useState<null | { kind: FaceRetakeKind; attempt: number; of: number }>(null);
  // 2026-12-14 (the user: a photo of a screen was accepted): the second selfie, head turned slightly (the server's liveness check).
  const [turned, setTurned] = useState<PhotoData | null>(null);

  const pairs = todayPairs(data);
  const open = openPairToday(data);
  const days = attendanceDays(data.attendanceList);
  const todayEntries = [...data.attendanceList].filter(a => longDay(timeOf(a)) === longDay(Date.now())).sort((a, b) => timeOf(a) - timeOf(b));
  const lastToday = todayEntries[todayEntries.length - 1] ?? null;
  const firstIn = pairs.find(p => p.inAt != null)?.inAt ?? null;
  const lastOut = [...pairs].reverse().find(p => p.outAt != null)?.outAt ?? null;
  const closedMinutes = pairs.reduce((m, p) => m + pairMinutes(p), 0);

  // 11f: before the milestone's scheduled date the actions are locked (milestone 4 has no schedule).
  const scheduled = saDateOf(details.companyProfile?.saDate);
  const locked = !m4 && scheduled != null && new Date(scheduled.getFullYear(), scheduled.getMonth(), scheduled.getDate()).getTime() > Date.now();

  // 2026-12-07 (the product owner: "If closing meeting done, you automatically take this as a punch out and open the pop-up for
  // selfie"): the punch out pop-up opens by itself once.
  useEffect(() => {
    if (params.autoPunchOut && open && !locked) openPopup('LOGOUT');
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  /** The popup closes on back. */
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
   * 2026-12-04 (punch reliability): a punch that could not be sent now (no answer, an untagged timeout, a status "0" reply) is
   * kept for the sync queue like an offline one, so every entry on the phone is sent or queued (the milestone sections unlock on
   * the entries). When even that fails the entry is taken off again: the sections unlock only on a punch kept on the phone.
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

  /** The punch not sent now: kept (the Admin's wording, never the raw error such as "timeout"), or not saved at all. */
  const notSent = async (a: Attendance, reason?: string | null) => {
    const kept = await keep(a);
    const text = kept ? t('attendance.queued') : t('attendance.notSaved');
    ui.alert(t('attendance.alert.title'), reason ? `${reason}\n\n${text}` : text, [{ text: t('common.ok'), onPress: kept ? () => finish(false) : undefined }], false);
  };

  /** submitData + handleSubmissionResponse */
  const submit = async (a: Attendance): Promise<boolean> => {
    const isLogout = a.attendanceType === 'LOGOUT';
    ui.showLoading();
    let r;
    try {
      r = await submitAttendance(app, a);
    } catch {
      ui.hideLoading();
      // Any failure, not only a tagged network error: the entry is kept and sent by the sync queue.
      await notSent(a);
      return false;
    }
    ui.hideLoading();
    await app.update();
    if (!isSuccess(r)) {
      await notSent(a, r.errorMessage);
      return false;
    }
    ui.alert(
      t('attendance.alert.title'),
      // 2026-12-17: a punch-out on the last visit day before the closing meeting is a break; the visit stays open.
      isLogout && isEarlyPunchOut(app.details) ? `${t('attendance.submitted')}\n\n${t('attendance.breakNote')}` : t('attendance.submitted'),
      [
        {
          text: t('common.ok'),
          onPress: async () => {
            // handleLogoutForTechUpgradation: in technology upgradation, punching out ends it on the phone. 2026-12-07: so does the
            // punch out after the closing meeting / final submission was sent (milestoneEnded).
            const ended = !!app.details?.milestoneEnded;
            if (isLogout && app.details && (isFourthMilestone(app.details) || ended)) {
              // 2026-12-04 (audit M10): the case stays on the phone while any of its entries still wait to be sent.
              if ((await app.queue.pendingCount(app.userId).catch(() => 1)) > 0) {
                ui.alert(t('attendance.alert.title'), t(ended ? 'attendance.closedPending' : 'attendance.logoutPending'), [{ text: t('common.ok'), onPress: () => finish(true) }], false);
                return;
              }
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

  /** saveData: sent now, or kept for the sync queue without a connection. */
  const saveData = async (a: Attendance) => {
    await app.update();
    if (await isNetworkAvailable()) {
      await submit(a);
    } else {
      await queueAttendance(app, a);
      const saved = t('attendance.savedLocally');
      ui.alert(t('attendance.alert.title'), a.attendanceType === 'LOGOUT' && isEarlyPunchOut(app.details) ? `${saved}\n\n${t('attendance.breakNote')}` : saved,
        [{ text: t('common.ok'), onPress: () => finish(false) }], false);
    }
  };

  const openPopup = (type: 'LOGIN' | 'LOGOUT') => {
    if (locked) return;
    setSelfie(null);
    setTurned(null);
    setFaceTries(0);
    setFaceRetake(null);
    setOpenedAt(new Date());
    setPopup(type);
  };

  /** Cancel / close: a selfie taken for this punch is removed again. */
  const closePopup = () => {
    if (selfie) removePhoto(app.photos, selfie).catch(() => undefined);
    if (turned) removePhoto(app.photos, turned).catch(() => undefined);
    setSelfie(null);
    setTurned(null);
    setPopup(null);
    setFaceTries(0);
    setFaceRetake(null);
  };

  /**
   * The selfie (one photo): capture, or retake (the old one is removed as the photo field's delete did). 2026-12-14: then the
   * second selfie with the head turned slightly is asked for at once (a new front selfie needs a new turned one).
   */
  const take = async () => {
    const photo = await capturer.capture('selfie');
    if (!photo) return;
    if (selfie) await removePhoto(app.photos, selfie);
    if (turned) await removePhoto(app.photos, turned).catch(() => undefined);
    setSelfie(photo);
    setTurned(null);
    setOpenedAt(new Date());
    ui.alert(t('punch.turn.title'), t('punch.turn.text'), [{ text: t('punch.turn.go'), onPress: () => void takeTurned() }], false);
  };

  /** 2026-12-14: the head-turned second selfie: capture, or retake. */
  const takeTurned = async () => {
    const photo = await capturer.capture('selfie');
    if (!photo) return;
    setTurned(old => {
      if (old) removePhoto(app.photos, old).catch(() => undefined);
      return photo;
    });
  };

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

  /**
   * "Punch in & submit" / "Punch out & submit": only with the selfie. 2026-12-04: the selfie is first matched with the registered
   * photo; a mismatch (or no clear face) clears it and asks for a retake until the Admin's number of selfies, then the punch is
   * recorded anyway (the server flags it for the Admin). Offline the punch is kept and checked by the server when it arrives.
   */
  const done = async () => {
    if (!selfie) return ui.snackbar(t('punch.selfieRequired'));
    if (!turned) return ui.snackbar(t('punch.turnRequired'));
    const shot = selfie;
    const second = turned;
    const attempt = faceTries + 1;
    const check = await checkFace(shot, second, attempt);
    if (check?.retake) {
      setFaceTries(attempt);
      setFaceRetake({ kind: retakeKind(check.faceStatus), attempt: attempt + 1, of: Math.max(check.attemptsAllowed ?? 0, attempt + 1) });
      await removePhoto(app.photos, shot).catch(() => undefined);
      await removePhoto(app.photos, second).catch(() => undefined);
      setSelfie(null);
      setTurned(null);
      return;
    }
    const type = nextPunch(data);
    const a = newAttendance(shot, null, type);
    a.turned = second;
    if (check || faceTries > 0) a.faceAttempts = attempt;
    // addEntry's reason, shown in the Admin's wording.
    if (addEntry(data, a)) return ui.snackbar(type === 'LOGIN' ? t('punch.notPunchedOut') : t('punch.notPunchedIn'));
    setSelfie(null);
    setTurned(null);
    setPopup(null);
    setFaceTries(0);
    setFaceRetake(null);
    await saveData(a);
  };

  const shownUri = selfieUri(lastToday?.selfie);
  const shownGeo = degreesText(lastToday?.selfie?.latitude, lastToday?.selfie?.longitude);
  const status = locked
    ? { tone: 'neutral' as const, icon: 'info' as const, title: t('attendance.status.lockedTitle'), text: t('attendance.status.lockedText') }
    : { tone: 'success' as const, icon: 'check' as const, title: t('attendance.status.openTitle'), text: t('attendance.status.openText') };

  const selfieGeo = geoText(selfie?.latitude, selfie?.longitude);
  const place = selfieGeo
    ? t('punch.place.autoDetected', { Location: selfieGeo })
    : location.state === 'ok' && location.geo
      ? t('punch.place.autoDetected', { Location: location.geo })
      : location.state === 'finding'
        ? t('punch.place.finding')
        : t('punch.place.withSelfie');
  const pairNo = popup === 'LOGOUT' ? pairs.length : pairs.length + 1;
  const shownDay = logDay != null ? days.find(d => d.date === logDay) ?? null : null;

  return (
    <Page testID="attendance">
      <HeroHeader title={t('attendance.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      {/* 2026-12-04: the last card scrolls clear of the phone's navigation bar. */}
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <Strip tone={status.tone} icon={status.icon} title={status.title} text={status.text} />

        <Card>
          <SectionLabel label={t('attendance.selfie.label')} style={{ marginTop: 0 }} />
          <View style={styles.selfieWrap}>
            {shownUri ? (
              <View style={styles.selfieRing}>
                <Image source={{ uri: shownUri }} style={styles.selfieImage} resizeMode="cover" testID="attendance-selfie-image" />
                <View style={styles.selfieCheck}>
                  <ZIcon name="check" size={12} color={C.tInverse} strokeWidth={2.6} />
                </View>
              </View>
            ) : (
              <View style={[styles.selfieEmpty, locked && { backgroundColor: C.muted }]}>
                <ZIcon name="camera" size={32} color={locked ? C.tMuted : C.primaryDark} />
              </View>
            )}
            {shownUri && lastToday ? (
              <View style={[z.rowCenter, { marginTop: 12 }]}>
                <ZIcon name="check" size={14} color={C.success} strokeWidth={2.4} />
                <Text style={[styles.selfieNote, { color: C.success, marginTop: 0, marginLeft: 4 }]} testID="attendance-selfie-note">
                  {t('attendance.selfie.captured', { Time: clock(timeOf(lastToday)) })}
                </Text>
              </View>
            ) : (
              <Text style={[styles.selfieNote, { color: locked ? C.tMuted : C.primaryDark, fontWeight: locked ? '400' : '700' }]} testID="attendance-selfie-note">
                {locked ? t('attendance.selfie.locked') : t('attendance.selfie.none')}
              </Text>
            )}
          </View>
          <View style={[styles.geoBox, shownGeo ? styles.geoBoxOn : null]}>
            {shownGeo ? <ZIcon name="map-pin" size={14} color={C.success} /> : null}
            <Text style={[styles.geoText, shownGeo ? { color: C.tPrimary, fontWeight: '600' } : null]}>{shownGeo ?? t('attendance.selfie.geoNone')}</Text>
          </View>
        </Card>

        <Card>
          <SectionLabel label={t('attendance.today.label', { Date: longDay(Date.now()) })} style={{ marginTop: 0 }} />
          <View style={styles.punchRow}>
            {locked ? (
              <LockedTile title={t('attendance.punchIn')} testID="punch-in-value" />
            ) : open ? (
              <View style={[styles.punchTile, styles.tileDone]}>
                <Text style={[styles.punchTitle, { color: C.success }]}>{t('attendance.punchIn')}</Text>
                <Text style={[styles.punchSub, { color: C.success }]} testID="punch-in-value">
                  {firstIn != null ? t('attendance.tile.recorded', { Time: clock(firstIn) }) : '--:-- --'}
                </Text>
              </View>
            ) : (
              <Pressable style={({ pressed }) => [styles.punchTile, styles.tileFilled, pressed && { opacity: 0.85 }]} onPress={() => openPopup('LOGIN')} testID="punch-in">
                <GradientFill />
                <Text style={[styles.punchTitle, { color: C.tInverse }]}>{t('attendance.punchIn')}</Text>
                <Text style={[styles.punchSub, { color: C.heroSubText }]} testID="punch-in-value">
                  {pairs.length > 0 ? t('attendance.tile.startPair', { Number: pairs.length + 1 }) : t('attendance.tile.start')}
                </Text>
              </Pressable>
            )}
            {locked ? (
              <LockedTile title={t('attendance.punchOut')} testID="punch-out-value" />
            ) : open ? (
              <Pressable style={({ pressed }) => [styles.punchTile, styles.tileFilled, pressed && { opacity: 0.85 }]} onPress={() => openPopup('LOGOUT')} testID="punch-out">
                <GradientFill />
                <Text style={[styles.punchTitle, { color: C.tInverse }]}>{t('attendance.punchOut')}</Text>
                <Text style={[styles.punchSub, { color: C.heroSubText }]} testID="punch-out-value">
                  {t('attendance.tile.closePair', { Number: pairs.length })}
                </Text>
              </Pressable>
            ) : lastOut != null ? (
              <View style={[styles.punchTile, styles.tileDone]}>
                <Text style={[styles.punchTitle, { color: C.success }]}>{t('attendance.punchOut')}</Text>
                <Text style={[styles.punchSub, { color: C.success }]} testID="punch-out-value">
                  {t('attendance.tile.recorded', { Time: clock(lastOut) })}
                </Text>
              </View>
            ) : (
              <LockedTile title={t('attendance.punchOut')} testID="punch-out-value" />
            )}
          </View>
          <View style={styles.divider} />
          {pairs.length > 0 ? (
            <View>
              <SectionLabel
                label={t('attendance.pairs.label', { Count: pairs.length })}
                style={{ marginTop: 0 }}
                right={
                  <Pressable onPress={() => setLogDay(days[days.length - 1]!.date)} hitSlop={8} testID="view-day-log">
                    <Text style={styles.link}>{t('attendance.pairs.viewDayLog')}</Text>
                  </Pressable>
                }
              />
              {pairs.map((p, i) => (
                <PairRow key={i} pair={p} index={i} />
              ))}
              <Text style={[z.sub, { marginTop: 4 }]} testID="working-hours">
                {t('attendance.pairs.workingHours', { Hours: dayHours(t, { minutes: closedMinutes, ongoing: open != null }) })}
              </Text>
            </View>
          ) : (
            <View style={z.rowBetween}>
              <Text style={[z.sub, { color: C.tMuted }]} testID="working-hours">
                {t('attendance.pairs.noHours')}
              </Text>
              <Text style={z.muted}>{t('attendance.pairs.none')}</Text>
            </View>
          )}
        </Card>

        <Card>
          <SectionLabel label={logTitle(t, m4, days.length)} style={{ marginTop: 0 }} />
          {days.length > 0 ? (
            <AttendanceTable days={days} onOpen={d => setLogDay(d.date)} />
          ) : (
            <View style={styles.emptyLog}>
              <View style={styles.emptyWell}>
                <ClockIcon size={24} color={C.tMuted} />
              </View>
              <Text style={styles.emptyTitle}>{t('attendance.log.emptyTitle')}</Text>
              <Text style={z.muted}>{t('attendance.log.emptyText')}</Text>
            </View>
          )}
        </Card>
        {days.length > 0 ? <DaysAttended days={days} /> : null}

        <View style={styles.note}>
          <ClockIcon size={18} color={C.primaryDark} />
          <View style={{ flex: 1, marginLeft: 10 }}>
            <Text style={styles.noteTitle}>{t('attendance.note.title')}</Text>
            <Text style={styles.noteText}>{t('attendance.note.text')}</Text>
          </View>
        </View>
      </ZScroll>

      {popup ? (
        <Sheet testID="punch-sheet">
          {/* 2026-12-04 (audit M9): on a short screen the popup scrolls instead of cutting off its buttons (the sheet keeps
              clear of the navigation bar: Sheet pads by the bottom inset). */}
          <ScrollView style={styles.popScroll} contentContainerStyle={styles.popScrollContent} keyboardShouldPersistTaps="handled" testID="punch-scroll">
          <View style={styles.popHead}>
            <View style={{ flex: 1 }}>
              <Text style={styles.caps}>{t('punch.caps')}</Text>
              <Text style={styles.popTitle}>{popup === 'LOGOUT' ? t('punch.titleOut') : t('punch.titleIn')}</Text>
              <Text style={styles.popSub} testID="punch-sub">
                {popup === 'LOGOUT' ? t('punch.subOut', { Number: pairNo }) : t('punch.subIn', { Number: pairNo })}
              </Text>
              {popup === 'LOGOUT' && details.milestoneEnded ? (
                <Text style={styles.popSub} testID="punch-after-closing">
                  {t('punch.afterClosing')}
                </Text>
              ) : null}
            </View>
            <Pressable onPress={closePopup} hitSlop={10} accessibilityLabel={t('common.close')} testID="punch-close">
              <ZIcon name="close" size={18} color={C.tMuted} />
            </Pressable>
          </View>
          <TimePlaceCard time={punchTime(openedAt)} place={place} />
          <PunchSelfie uri={selfieUri(selfie)} onPress={take} testID="attendance-selfie" />
          {selfie ? <TurnedSelfie taken={!!turned} onPress={() => void takeTurned()} /> : null}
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
          <View style={styles.popButtons}>
            <ZButton title={t('common.cancel')} variant="ghost" onPress={closePopup} style={styles.cancel} testID="punch-cancel" />
            <SubmitButton title={popup === 'LOGOUT' ? t('punch.submitOut') : t('punch.submitIn')} ready={!!selfie && !!turned} onPress={done} style={{ flex: 1, marginLeft: 12 }} testID="punch-done" />
          </View>
          </ScrollView>
        </Sheet>
      ) : null}

      {shownDay ? <DayLogSheet day={shownDay} index={days.indexOf(shownDay)} onClose={() => setLogDay(null)} /> : null}
    </Page>
  );
}

/**
 * The popup's selfie box (03c / 03e, tidied 2026-12-02): one camera icon (the photo tile, which also captures), the state
 * and geo-tag line, and one dark filled button in the middle: Capture selfie, then Retake under the photo.
 */
export function PunchSelfie({ uri, onPress, testID }: { uri: string | null; onPress: () => void; testID?: string }) {
  const t = useT();
  return (
    <View style={[styles.shotBox, !uri && styles.shotBoxEmpty]} testID={testID ? `${testID}-box` : undefined}>
      {uri ? (
        <Image source={{ uri }} style={styles.shotPhoto} resizeMode="cover" testID={testID ? `${testID}-image` : undefined} />
      ) : (
        <Pressable style={styles.shotTile} onPress={onPress} accessibilityLabel={t('punch.selfie.capture')} testID={testID ? `${testID}-tile` : undefined}>
          <ZIcon name="camera" size={28} color={C.primaryDark} />
        </Pressable>
      )}
      <View style={[z.rowCenter, { marginTop: 10 }]}>
        {uri ? <ZIcon name="check" size={14} color={C.success} strokeWidth={2.4} /> : null}
        <Text style={[styles.shotState, uri ? { color: C.success, marginLeft: 4 } : null]}>{uri ? t('punch.selfie.captured') : t('punch.selfie.required')}</Text>
      </View>
      {uri ? (
        <View style={[z.rowCenter, { marginTop: 4 }]}>
          <ZIcon name="map-pin" size={12} color={C.tMuted} />
          <Text style={[z.muted, { marginLeft: 4 }]}>{t('punch.selfie.geoTagged')}</Text>
        </View>
      ) : (
        <Text style={[z.muted, { marginTop: 4, textAlign: 'center' }]}>{t('punch.selfie.hint')}</Text>
      )}
      <Pressable style={({ pressed }) => [styles.shotButton, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID={testID}>
        <Text style={styles.shotButtonText}>{uri ? t('punch.selfie.retake') : t('punch.selfie.capture')}</Text>
      </Pressable>
    </View>
  );
}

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
    <View style={styles.turnBox} testID="attendance-turned-box">
      <View style={z.rowCenter}>
        <ZIcon name={taken ? 'check' : 'camera'} size={14} color={taken ? C.success : C.primaryDark} strokeWidth={2.4} />
        <Text style={[styles.turnState, taken ? { color: C.success } : null]} testID="attendance-turned-state">
          {taken ? t('punch.turn.taken') : t('punch.turn.needed')}
        </Text>
      </View>
      <Text style={[z.muted, styles.turnHint]}>{t('punch.turn.hint')}</Text>
      <Pressable style={({ pressed }) => [styles.shotButton, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID="attendance-turned">
        <Text style={styles.shotButtonText}>{taken ? t('punch.turn.retake') : t('punch.turn.capture')}</Text>
      </Pressable>
    </View>
  );
}

function LockedTile({ title, testID }: { title: string; testID: string }) {
  return (
    <View style={[styles.punchTile, styles.tileLocked]}>
      <Text style={[styles.punchTitle, { color: C.tMuted }]}>{title}</Text>
      <Text style={styles.punchSub} testID={testID}>
        --:-- --
      </Text>
    </View>
  );
}

/** A row of today's punch pairs (03b): number, in > out, the hours or "Ongoing". */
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
      <Text style={[styles.pairHours, ongoing && { color: C.primaryDark }]} testID={`pair-${index + 1}-hours`}>
        {ongoing ? t('attendance.pairs.ongoing') : pair.inAt != null ? formatMinutes(pairMinutes(pair)) : '—'}
      </Text>
    </View>
  );
}

const COLS = [1.9, 0.85, 0.85, 1.05, 0.75, 1.35];

/** The milestone log by day (03b): day / date, first in, last out, hours, selfie, status. A row opens its day log. */
function AttendanceTable({ days, onOpen }: { days: AttendanceDay[]; onOpen: (d: AttendanceDay) => void }) {
  const t = useT();
  return (
    <View>
      <View style={[styles.tr, styles.thRow]}>
        {[t('attendance.log.col.day'), t('attendance.log.col.in'), t('attendance.log.col.out'), t('attendance.log.col.hours'), t('attendance.log.col.selfie'), t('attendance.log.col.status')].map((h, i) => (
          <Text key={i} style={[styles.th, { flex: COLS[i] }, i === 5 && { textAlign: 'right' }]}>
            {h}
          </Text>
        ))}
      </View>
      {days.map((d, index) => {
        const status = dayStatus(d);
        const today = longDay(d.date) === longDay(Date.now());
        const hasSelfie = d.pairs.some(p => p.inEntry?.selfie || p.outEntry?.selfie);
        return (
          <Pressable
            key={d.date}
            style={[styles.tr, styles.dayRow, { borderLeftColor: status === 'PRESENT' ? C.success : status === 'IN PROGRESS' ? C.primaryDark : C.warning }, status === 'IN PROGRESS' && { backgroundColor: C.primaryBg }]}
            onPress={() => onOpen(d)}
            testID={`log-${index}`}
          >
            <View style={{ flex: COLS[0] }}>
              <Text style={styles.day}>{t('attendance.log.day', { Number: index + 1 })}</Text>
              <Text style={styles.date}>
                {today
                  ? t('attendance.log.dateToday', { Date: longDay(d.date) })
                  : (d.pairs.length === 1 ? t('attendance.log.datePairs.one', { Date: longDay(d.date), Count: d.pairs.length }) : t('attendance.log.datePairs.other', { Date: longDay(d.date), Count: d.pairs.length }))}
              </Text>
            </View>
            <Text style={[styles.td, { flex: COLS[1] }]}>{d.firstIn != null ? clock24(d.firstIn) : '--:--'}</Text>
            <Text style={[styles.td, { flex: COLS[2] }]}>{!d.ongoing && d.lastOut != null ? clock24(d.lastOut) : '--:--'}</Text>
            <Text style={[styles.td, { flex: COLS[3] }]} testID={`log-${index}-hours`}>
              {formatMinutes(d.minutes)}
            </Text>
            <View style={{ flex: COLS[4], alignItems: 'flex-start' }}>
              {hasSelfie ? (
                <View style={styles.tick}>
                  <ZIcon name="check" size={10} color={C.success} strokeWidth={2.6} />
                </View>
              ) : (
                <Text style={styles.td}>—</Text>
              )}
            </View>
            <View style={{ flex: COLS[5], alignItems: 'flex-end' }}>
              <Chip label={statusLabel(t, status)} tone={status === 'PRESENT' ? 'success' : status === 'IN PROGRESS' ? 'primary' : 'warning'} testID={`log-${index}-status`} />
            </View>
          </Pressable>
        );
      })}
    </View>
  );
}

function Chip({ label, tone, outline, testID }: { label: string; tone: 'success' | 'primary' | 'warning'; outline?: boolean; testID?: string }) {
  const t = { success: { bg: C.successBg, fg: C.successText }, primary: { bg: C.primaryBg, fg: C.primaryDark }, warning: { bg: C.warningBg, fg: C.warningText } }[tone];
  return (
    <View style={[styles.chip, { backgroundColor: t.bg }, outline && { borderColor: t.fg, borderWidth: 1 }]}>
      <Text style={[styles.chipText, { color: t.fg }]} testID={testID}>
        {label}
      </Text>
    </View>
  );
}

/** "Total days attended" (03b): complete days of the recorded ones, the hours of all, the share completed. */
function DaysAttended({ days }: { days: AttendanceDay[] }) {
  const t = useT();
  const complete = days.filter(d => dayStatus(d) === 'PRESENT').length;
  const progressDay = days.findIndex(d => dayStatus(d) === 'IN PROGRESS');
  const inProgress = progressDay >= 0 ? 1 : 0;
  const minutes = days.reduce((m, d) => m + d.minutes, 0);
  const share = days.length ? complete / days.length : 0;
  const parts = [t('attendance.days.complete', { Count: complete }), inProgress ? t('attendance.days.inProgress', { Count: inProgress }) : null, t('attendance.days.total', { Hours: formatMinutes(minutes) })]
    .filter(Boolean)
    .join(' · ');
  return (
    <View>
      <View style={styles.totals}>
        <View style={z.rowBetween}>
          <View style={{ flex: 1 }}>
            <Text style={styles.totalsLabel}>{t('attendance.days.label')}</Text>
            <Text style={styles.totalsSub} testID="days-summary">
              {parts}
            </Text>
          </View>
          <View style={styles.totalsPill}>
            <Text style={styles.totalsValue} testID="days-attended">{`${complete} / ${days.length}`}</Text>
          </View>
        </View>
        <View style={styles.track}>
          <View style={[styles.trackFill, { width: `${Math.round(share * 100)}%` }]} />
        </View>
      </View>
      <Text style={styles.caption}>
        {progressDay >= 0
          ? t('attendance.days.captionInProgress', { Percent: Math.round(share * 100), Number: progressDay + 1 })
          : t('attendance.days.caption', { Percent: Math.round(share * 100) })}
      </Text>
    </View>
  );
}

/** The day log (03d): every punch pair of a day with its in, out and hours, and the day's total. */
function DayLogSheet({ day, index, onClose }: { day: AttendanceDay; index: number; onClose: () => void }) {
  const t = useT();
  const ongoing = day.pairs.filter(p => p.inAt != null && p.outAt == null).length;
  return (
    <Sheet testID="day-log-sheet">
      <View style={styles.popHead}>
        <View style={{ flex: 1 }}>
          <Text style={styles.caps}>{t('attendance.dayLog.caps')}</Text>
          <Text style={styles.popTitle}>{t('attendance.dayLog.title', { Number: index + 1, Date: longDay(day.date) })}</Text>
        </View>
        <Pressable style={styles.roundClose} onPress={onClose} hitSlop={8} accessibilityLabel={t('common.close')} testID="day-log-x">
          <ZIcon name="close" size={16} color={C.tSecondary} />
        </Pressable>
      </View>
      <View style={[z.rowBetween, styles.logHeadRow]}>
        <Text style={styles.popSub} testID="day-log-sub">
          {ongoing
            ? (day.pairs.length === 1 ? t('attendance.dayLog.recordedOngoing.one', { Count: day.pairs.length, Ongoing: ongoing }) : t('attendance.dayLog.recordedOngoing.other', { Count: day.pairs.length, Ongoing: ongoing }))
            : (day.pairs.length === 1 ? t('attendance.dayLog.recorded.one', { Count: day.pairs.length }) : t('attendance.dayLog.recorded.other', { Count: day.pairs.length }))}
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
                    <ClockIcon size={12} color={C.primaryDark} />
                  )}
                </View>
                <Text style={[styles.logHours, open && { color: C.primaryDark }]}>{open ? t('attendance.dayLog.ongoing') : p.inAt != null ? formatMinutes(pairMinutes(p)) : '—'}</Text>
              </View>
            </View>
          );
        })}
        <View style={styles.dayTotal}>
          <Text style={styles.dayTotalLabel}>{t('attendance.dayLog.total')}</Text>
          <Text style={styles.dayTotalValue} testID="day-log-day-total">
            {dayHours(t, day)}
          </Text>
        </View>
      </ZScroll>
      <SubmitButton title={t('common.close')} ready onPress={onClose} style={{ marginTop: 20 }} testID="day-log-close" />
    </Sheet>
  );
}

const styles = StyleSheet.create({
  popScroll: { flexGrow: 0 },
  popScrollContent: { paddingBottom: 4 },
  selfieWrap: { alignItems: 'center', paddingVertical: 8 },
  selfieRing: { width: 108, height: 108, borderRadius: 54, borderWidth: 3, borderColor: C.success, alignItems: 'center', justifyContent: 'center' },
  selfieImage: { width: 98, height: 98, borderRadius: 49 },
  selfieCheck: { position: 'absolute', right: 2, bottom: 6, width: 24, height: 24, borderRadius: 12, backgroundColor: C.success, borderColor: C.surface, borderWidth: 2, alignItems: 'center', justifyContent: 'center' },
  selfieEmpty: { width: 104, height: 104, borderRadius: 52, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  selfieNote: { fontSize: 13, fontWeight: '700', marginTop: 12 },
  geoBox: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', borderColor: C.border, borderWidth: 1, borderRadius: 8, backgroundColor: C.bg, paddingHorizontal: 10, paddingVertical: 8, marginTop: 10 },
  geoBoxOn: { backgroundColor: C.successBg, borderColor: C.successBg },
  geoText: { fontSize: 11, color: C.tMuted, textAlign: 'center', marginLeft: 6, flexShrink: 1 },
  punchRow: { flexDirection: 'row', gap: 14, marginTop: 6 },
  punchTile: { flex: 1, minHeight: 64, borderRadius: 12, alignItems: 'center', justifyContent: 'center', paddingVertical: 8 },
  tileFilled: { backgroundColor: C.primary, overflow: 'hidden' },
  tileDone: { backgroundColor: C.successBg, borderColor: C.success, borderWidth: 1 },
  tileLocked: { backgroundColor: C.muted },
  punchTitle: { fontSize: 15, fontWeight: '700' },
  punchSub: { fontSize: 11, color: C.tMuted, marginTop: 3, textAlign: 'center' },
  divider: { height: 1, backgroundColor: C.divider, marginVertical: 14 },
  link: { fontSize: 12, fontWeight: '600', color: C.primaryDark },
  pairRow: { flexDirection: 'row', alignItems: 'center', borderColor: C.border, borderWidth: 1, borderRadius: 10, backgroundColor: C.surface, paddingHorizontal: 10, minHeight: 36, paddingVertical: 6, marginBottom: 6 },
  pairRowOpen: { backgroundColor: C.primaryBg, borderColor: C.primaryEdge },
  pairNo: { width: 20, height: 20, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 10 },
  pairNoText: { fontSize: 11, fontWeight: '700', color: C.primaryDark },
  pairTime: { fontSize: 13, fontWeight: '600', color: C.tPrimary, marginRight: 10 },
  pairHours: { marginLeft: 'auto', fontSize: 12, fontWeight: '700', color: C.success },
  emptyLog: { alignItems: 'center', paddingVertical: 12 },
  emptyWell: { width: 52, height: 52, borderRadius: 26, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center', marginBottom: 10 },
  emptyTitle: { fontSize: 14, fontWeight: '700', color: C.tMuted, marginBottom: 2 },
  tr: { flexDirection: 'row', alignItems: 'center', paddingVertical: 8 },
  thRow: { borderBottomColor: C.divider, borderBottomWidth: 1, paddingTop: 0, paddingLeft: 11 },
  dayRow: { borderLeftWidth: 3, paddingLeft: 8, paddingRight: 4, marginTop: 6, backgroundColor: C.bg, borderRadius: 6, minHeight: 52 },
  th: { fontSize: 11, fontWeight: '700', color: C.tMuted, letterSpacing: 0.2 },
  td: { fontSize: 11, color: C.tPrimary, fontWeight: '600' },
  day: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  date: { fontSize: 11, color: C.tMuted, marginTop: 2 },
  tick: { width: 16, height: 16, borderRadius: 8, backgroundColor: C.successBg, alignItems: 'center', justifyContent: 'center' },
  chip: { borderRadius: 10, paddingHorizontal: 8, paddingVertical: 3 },
  chipText: { fontSize: 11, fontWeight: '700' },
  totals: { backgroundColor: C.successBg, borderRadius: 12, padding: 14, marginTop: 4 },
  totalsLabel: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  totalsSub: { fontSize: 12, color: C.tSecondary, marginTop: 2 },
  totalsPill: { backgroundColor: C.surface, borderRadius: 14, paddingHorizontal: 14, paddingVertical: 4, marginLeft: 8 },
  totalsValue: { fontSize: 15, fontWeight: '700', color: C.tPrimary },
  track: { height: 6, borderRadius: 3, backgroundColor: C.surface, marginTop: 12, overflow: 'hidden' },
  trackFill: { height: 6, borderRadius: 3, backgroundColor: C.success },
  caption: { fontSize: 11, color: C.tMuted, textAlign: 'center', marginTop: 8 },
  note: { flexDirection: 'row', alignItems: 'flex-start', backgroundColor: C.primaryBg, borderRadius: 12, padding: 14, marginTop: 16 },
  noteTitle: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  noteText: { fontSize: 12, color: C.tSecondary, marginTop: 2 },
  popHead: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 14 },
  caps: { fontSize: 11, fontWeight: '700', color: C.tPrimary, letterSpacing: 0.5, marginBottom: 2 },
  popTitle: { fontSize: 20, fontWeight: '700', color: C.tPrimary },
  popSub: { fontSize: 12, color: C.tSecondary, marginTop: 4 },
  popButtons: { flexDirection: 'row', marginTop: 16 },
  faceRetake: { marginTop: 12 },
  turnBox: { marginTop: 12, padding: 12, borderRadius: 12, borderWidth: 1, borderColor: C.border, alignItems: 'center' },
  turnState: { marginLeft: 4, fontSize: 13, fontWeight: '700', color: C.primaryDark },
  turnHint: { marginTop: 4, textAlign: 'center' },
  faceNote: { marginTop: 10, textAlign: 'center' },
  cancel: { width: 140, minHeight: 52, borderRadius: 12 },
  shotBox: { alignItems: 'center', borderColor: C.primary, borderWidth: 1.5, borderRadius: 12, paddingVertical: 16, paddingHorizontal: 14 },
  shotBoxEmpty: { backgroundColor: C.primaryBg },
  shotTile: { width: 72, height: 72, borderRadius: 36, backgroundColor: C.surface, borderColor: C.primaryEdge, borderWidth: 1, alignItems: 'center', justifyContent: 'center' },
  shotPhoto: { width: 96, height: 116, borderRadius: 10, backgroundColor: C.tPrimary },
  shotState: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  /** The dark shade of the app colour, white text: the one action of the box. */
  shotButton: { marginTop: 12, minWidth: 150, height: 40, paddingHorizontal: 24, borderRadius: 10, backgroundColor: C.primaryDark, alignItems: 'center', justifyContent: 'center' },
  shotButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse },
  roundClose: { width: 32, height: 32, borderRadius: 16, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  logHeadRow: { marginTop: -10, paddingBottom: 12, marginBottom: 12, borderBottomColor: C.divider, borderBottomWidth: 1 },
  logTotal: { fontSize: 17, fontWeight: '700', color: C.primaryDark },
  logCard: { borderColor: C.border, borderWidth: 1, borderRadius: 12, padding: 12, marginBottom: 10, backgroundColor: C.surface },
  logCardOpen: { borderColor: C.primaryDark, borderWidth: 1.5, backgroundColor: C.primaryBg },
  logCardHead: { paddingBottom: 10, borderBottomColor: C.divider, borderBottomWidth: 1 },
  logPairTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  logTime: { fontSize: 12, fontWeight: '600', color: C.tPrimary },
  logHours: { marginLeft: 'auto', fontSize: 12, fontWeight: '700', color: C.success },
  dayTotal: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', backgroundColor: C.successBg, borderRadius: 10, paddingHorizontal: 14, minHeight: 44, paddingVertical: 10, marginTop: 4 },
  dayTotalLabel: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  dayTotalValue: { fontSize: 13, fontWeight: '700', color: C.success },
});
