import React, { useEffect, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  FINDING_LOCATION,
  fileUri,
  findCurrentLocation,
  formatDate,
  isNetworkAvailable,
  isNetworkError,
  isSuccess,
  removePhoto,
  useBackHandler,
  useNavigation,
  useRoute,
  useUi,
  type PhotoData,
} from '@zed/shared';
import { useSa } from '../app/context';
import {
  addEntry,
  attendanceDays,
  formatMinutes,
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
import { isFourthMilestone, UNKNOWN_ERROR, type Attendance } from '../models';
import { C, Card, GradientFill, HeroHeader, Page, SectionLabel, Sheet, Strip, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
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
const dayHours = (day: { minutes: number; ongoing: boolean }) => `${formatMinutes(day.minutes)}${day.ongoing ? ' + ongoing' : ''}`;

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
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ onResult?: Result }>();
  const capturer = useSaPhotoCapture();
  const details = app.details!;
  const data = details.attendanceData!;
  const m4 = isFourthMilestone(details);
  const [popup, setPopup] = useState<null | 'LOGIN' | 'LOGOUT'>(null);
  const [selfie, setSelfie] = useState<PhotoData | null>(null);
  const [openedAt, setOpenedAt] = useState(() => new Date());
  const [logDay, setLogDay] = useState<number | null>(null);
  const location = useAutoLocation(popup != null);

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

  /** submitData + handleSubmissionResponse */
  const submit = async (a: Attendance): Promise<boolean> => {
    const isLogout = a.attendanceType === 'LOGOUT';
    ui.showLoading();
    let r;
    try {
      r = await submitAttendance(app, a);
    } catch (e) {
      ui.hideLoading();
      // New: no answer -> the entry stays pending and is sent when the connection returns.
      if (isNetworkError(e)) await queueAttendance(app, a);
      ui.alert('Alert', isNetworkError(e) ? e.message : UNKNOWN_ERROR, [{ text: 'OK' }], false);
      return false;
    }
    ui.hideLoading();
    await app.update();
    if (!isSuccess(r)) {
      ui.alert('Alert', r.errorMessage ?? UNKNOWN_ERROR, [{ text: 'OK' }], false);
      return false;
    }
    ui.alert(
      'Alert',
      'Data submitted successfully',
      [
        {
          text: 'OK',
          onPress: async () => {
            // handleLogoutForTechUpgradation: in technology upgradation, punching out ends it on the phone.
            if (isLogout && app.details && isFourthMilestone(app.details)) {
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
      ui.alert('Alert', 'Network unavailable, your data will be saved locally.', [{ text: 'OK', onPress: () => finish(false) }], false);
    }
  };

  const openPopup = (type: 'LOGIN' | 'LOGOUT') => {
    if (locked) return;
    setSelfie(null);
    setOpenedAt(new Date());
    setPopup(type);
  };

  /** Cancel / close: a selfie taken for this punch is removed again. */
  const closePopup = () => {
    if (selfie) removePhoto(app.photos, selfie).catch(() => undefined);
    setSelfie(null);
    setPopup(null);
  };

  /** The selfie (one photo): capture, or retake (the old one is removed as the photo field's delete did). */
  const take = async () => {
    const photo = await capturer.capture('camera');
    if (!photo) return;
    if (selfie) await removePhoto(app.photos, selfie);
    setSelfie(photo);
    setOpenedAt(new Date());
  };

  /** "Punch in & submit" / "Punch out & submit": only with the selfie. */
  const done = async () => {
    if (!selfie) return ui.snackbar('Please capture selfie');
    const type = nextPunch(data);
    const a = newAttendance(selfie, null, type);
    const error = addEntry(data, a);
    if (error) return ui.snackbar(error);
    setSelfie(null);
    setPopup(null);
    await saveData(a);
  };

  const shownUri = selfieUri(lastToday?.selfie);
  const shownGeo = degreesText(lastToday?.selfie?.latitude, lastToday?.selfie?.longitude);
  const status = locked
    ? { tone: 'neutral' as const, icon: 'info' as const, title: 'No milestone activity today', text: 'Attendance actions are locked.' }
    : { tone: 'success' as const, icon: 'check' as const, title: 'Today is a scheduled activity day', text: 'Attendance actions are unlocked.' };

  const selfieGeo = geoText(selfie?.latitude, selfie?.longitude);
  const place = selfieGeo
    ? `${selfieGeo} · auto-detected`
    : location.state === 'ok' && location.geo
      ? `${location.geo} · auto-detected`
      : location.state === 'finding'
        ? FINDING_LOCATION
        : 'Location is captured with the selfie';
  const pairNo = popup === 'LOGOUT' ? pairs.length : pairs.length + 1;
  const shownDay = logDay != null ? days.find(d => d.date === logDay) ?? null : null;

  return (
    <Page testID="attendance">
      <HeroHeader title="Attendance" subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={z.screenPad}>
        <Strip tone={status.tone} icon={status.icon} title={status.title} text={status.text} />

        <Card>
          <SectionLabel label="Selfie" style={{ marginTop: 0 }} />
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
                  {`Selfie captured — ${clock(timeOf(lastToday))}`}
                </Text>
              </View>
            ) : (
              <Text style={[styles.selfieNote, { color: locked ? C.tMuted : C.primaryDark, fontWeight: locked ? '400' : '700' }]} testID="attendance-selfie-note">
                {locked ? 'Not available — locked' : 'No selfie yet — captured at punch-in'}
              </Text>
            )}
          </View>
          <View style={[styles.geoBox, shownGeo ? styles.geoBoxOn : null]}>
            {shownGeo ? <ZIcon name="map-pin" size={14} color={C.success} /> : null}
            <Text style={[styles.geoText, shownGeo ? { color: C.tPrimary, fontWeight: '600' } : null]}>{shownGeo ?? 'Geo-tag will be attached automatically'}</Text>
          </View>
        </Card>

        <Card>
          <SectionLabel label={`Today · ${longDay(Date.now())}`} style={{ marginTop: 0 }} />
          <View style={styles.punchRow}>
            {locked ? (
              <LockedTile title="Punch-in" testID="punch-in-value" />
            ) : open ? (
              <View style={[styles.punchTile, styles.tileDone]}>
                <Text style={[styles.punchTitle, { color: C.success }]}>Punch-in</Text>
                <Text style={[styles.punchSub, { color: C.success }]} testID="punch-in-value">
                  {firstIn != null ? `${clock(firstIn)} · recorded` : '--:-- --'}
                </Text>
              </View>
            ) : (
              <Pressable style={({ pressed }) => [styles.punchTile, styles.tileFilled, pressed && { opacity: 0.85 }]} onPress={() => openPopup('LOGIN')} testID="punch-in">
                <GradientFill />
                <Text style={[styles.punchTitle, { color: C.tInverse }]}>Punch-in</Text>
                <Text style={[styles.punchSub, { color: C.heroSubText }]} testID="punch-in-value">
                  {pairs.length > 0 ? `Tap to start pair ${pairs.length + 1}` : 'Tap to start'}
                </Text>
              </Pressable>
            )}
            {locked ? (
              <LockedTile title="Punch-out" testID="punch-out-value" />
            ) : open ? (
              <Pressable style={({ pressed }) => [styles.punchTile, styles.tileFilled, pressed && { opacity: 0.85 }]} onPress={() => openPopup('LOGOUT')} testID="punch-out">
                <GradientFill />
                <Text style={[styles.punchTitle, { color: C.tInverse }]}>Punch-out</Text>
                <Text style={[styles.punchSub, { color: C.heroSubText }]} testID="punch-out-value">
                  {`Tap to close pair ${pairs.length}`}
                </Text>
              </Pressable>
            ) : lastOut != null ? (
              <View style={[styles.punchTile, styles.tileDone]}>
                <Text style={[styles.punchTitle, { color: C.success }]}>Punch-out</Text>
                <Text style={[styles.punchSub, { color: C.success }]} testID="punch-out-value">
                  {`${clock(lastOut)} · recorded`}
                </Text>
              </View>
            ) : (
              <LockedTile title="Punch-out" testID="punch-out-value" />
            )}
          </View>
          <View style={styles.divider} />
          {pairs.length > 0 ? (
            <View>
              <SectionLabel
                label={`Today's punch pairs · ${pairs.length}`}
                style={{ marginTop: 0 }}
                right={
                  <Pressable onPress={() => setLogDay(days[days.length - 1]!.date)} hitSlop={8} testID="view-day-log">
                    <Text style={styles.link}>View day log</Text>
                  </Pressable>
                }
              />
              {pairs.map((p, i) => (
                <PairRow key={i} pair={p} index={i} />
              ))}
              <Text style={[z.sub, { marginTop: 4 }]} testID="working-hours">
                {`Working hours today: ${dayHours({ minutes: closedMinutes, ongoing: open != null })}`}
              </Text>
            </View>
          ) : (
            <View style={z.rowBetween}>
              <Text style={[z.sub, { color: C.tMuted }]} testID="working-hours">
                Working hours: --h --m
              </Text>
              <Text style={z.muted}>No punch pairs yet</Text>
            </View>
          )}
        </Card>

        <Card>
          <SectionLabel label={`${m4 ? 'Technology upgradation' : 'Milestone'} attendance log${days.length > 0 ? ` — ${days.length} ${days.length === 1 ? 'day' : 'days'}` : ''}`} style={{ marginTop: 0 }} />
          {days.length > 0 ? (
            <AttendanceTable days={days} onOpen={d => setLogDay(d.date)} />
          ) : (
            <View style={styles.emptyLog}>
              <View style={styles.emptyWell}>
                <ClockIcon size={24} color={C.tMuted} />
              </View>
              <Text style={styles.emptyTitle}>No attendance recorded yet</Text>
              <Text style={z.muted}>Days appear here as you punch in and out.</Text>
            </View>
          )}
        </Card>
        {days.length > 0 ? <DaysAttended days={days} /> : null}

        <View style={styles.note}>
          <ClockIcon size={18} color={C.primaryDark} />
          <View style={{ flex: 1, marginLeft: 10 }}>
            <Text style={styles.noteTitle}>Multiple punches allowed</Text>
            <Text style={styles.noteText}>More than one punch-in / punch-out pair can be recorded in a day. Hours of all pairs are totalled for the day.</Text>
          </View>
        </View>
      </ZScroll>

      {popup ? (
        <Sheet testID="punch-sheet">
          <View style={styles.popHead}>
            <View style={{ flex: 1 }}>
              <Text style={styles.caps}>ATTENDANCE</Text>
              <Text style={styles.popTitle}>{popup === 'LOGOUT' ? 'Punch out' : 'Punch in'}</Text>
              <Text style={styles.popSub} testID="punch-sub">
                {popup === 'LOGOUT' ? `Closing punch pair ${pairNo} of today.` : `Starting punch pair ${pairNo} of today.`}
              </Text>
            </View>
            <Pressable onPress={closePopup} hitSlop={10} accessibilityLabel="Close" testID="punch-close">
              <ZIcon name="close" size={18} color={C.tMuted} />
            </Pressable>
          </View>
          <TimePlaceCard time={punchTime(openedAt)} place={place} />
          <PunchSelfie uri={selfieUri(selfie)} onPress={take} testID="attendance-selfie" />
          <View style={styles.popButtons}>
            <ZButton title="Cancel" variant="ghost" onPress={closePopup} style={styles.cancel} testID="punch-cancel" />
            <SubmitButton title={popup === 'LOGOUT' ? 'Punch out & submit' : 'Punch in & submit'} ready={!!selfie} onPress={done} style={{ flex: 1, marginLeft: 12 }} testID="punch-done" />
          </View>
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
  return (
    <View style={[styles.shotBox, !uri && styles.shotBoxEmpty]} testID={testID ? `${testID}-box` : undefined}>
      {uri ? (
        <Image source={{ uri }} style={styles.shotPhoto} resizeMode="cover" testID={testID ? `${testID}-image` : undefined} />
      ) : (
        <Pressable style={styles.shotTile} onPress={onPress} accessibilityLabel="Capture selfie" testID={testID ? `${testID}-tile` : undefined}>
          <ZIcon name="camera" size={28} color={C.primaryDark} />
        </Pressable>
      )}
      <View style={[z.rowCenter, { marginTop: 10 }]}>
        {uri ? <ZIcon name="check" size={14} color={C.success} strokeWidth={2.4} /> : null}
        <Text style={[styles.shotState, uri ? { color: C.success, marginLeft: 4 } : null]}>{uri ? 'Selfie captured' : 'Selfie required'}</Text>
      </View>
      {uri ? (
        <View style={[z.rowCenter, { marginTop: 4 }]}>
          <ZIcon name="map-pin" size={12} color={C.tMuted} />
          <Text style={[z.muted, { marginLeft: 4 }]}>Geo-tagged</Text>
        </View>
      ) : (
        <Text style={[z.muted, { marginTop: 4, textAlign: 'center' }]}>A geo-tagged selfie must be captured for every punch.</Text>
      )}
      <Pressable style={({ pressed }) => [styles.shotButton, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID={testID}>
        <Text style={styles.shotButtonText}>{uri ? 'Retake' : 'Capture selfie'}</Text>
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
        {ongoing ? 'Ongoing' : pair.inAt != null ? formatMinutes(pairMinutes(pair)) : '—'}
      </Text>
    </View>
  );
}

const COLS = [1.9, 0.85, 0.85, 1.05, 0.75, 1.35];

/** The milestone log by day (03b): day / date, first in, last out, hours, selfie, status. A row opens its day log. */
function AttendanceTable({ days, onOpen }: { days: AttendanceDay[]; onOpen: (d: AttendanceDay) => void }) {
  return (
    <View>
      <View style={[styles.tr, styles.thRow]}>
        {['DAY / DATE', 'IN', 'OUT', 'HRS', 'SELFIE', 'STATUS'].map((h, i) => (
          <Text key={h} style={[styles.th, { flex: COLS[i] }, i === 5 && { textAlign: 'right' }]}>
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
              <Text style={styles.day}>{`Day ${index + 1}`}</Text>
              <Text style={styles.date}>{`${longDay(d.date)} · ${today ? 'Today' : `${d.pairs.length} ${d.pairs.length === 1 ? 'pair' : 'pairs'}`}`}</Text>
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
              <Chip label={status} tone={status === 'PRESENT' ? 'success' : status === 'IN PROGRESS' ? 'primary' : 'warning'} testID={`log-${index}-status`} />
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
  const complete = days.filter(d => dayStatus(d) === 'PRESENT').length;
  const progressDay = days.findIndex(d => dayStatus(d) === 'IN PROGRESS');
  const inProgress = progressDay >= 0 ? 1 : 0;
  const minutes = days.reduce((m, d) => m + d.minutes, 0);
  const share = days.length ? complete / days.length : 0;
  const parts = [`${complete} complete`, inProgress ? `${inProgress} in progress` : null, `Total ${formatMinutes(minutes)}`].filter(Boolean).join(' · ');
  return (
    <View>
      <View style={styles.totals}>
        <View style={z.rowBetween}>
          <View style={{ flex: 1 }}>
            <Text style={styles.totalsLabel}>Total days attended</Text>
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
      <Text style={styles.caption}>{`${Math.round(share * 100)}% attendance completed${progressDay >= 0 ? ` · Day ${progressDay + 1} in progress` : ''}`}</Text>
    </View>
  );
}

/** The day log (03d): every punch pair of a day with its in, out and hours, and the day's total. */
function DayLogSheet({ day, index, onClose }: { day: AttendanceDay; index: number; onClose: () => void }) {
  const ongoing = day.pairs.filter(p => p.inAt != null && p.outAt == null).length;
  return (
    <Sheet testID="day-log-sheet">
      <View style={styles.popHead}>
        <View style={{ flex: 1 }}>
          <Text style={styles.caps}>ATTENDANCE LOG</Text>
          <Text style={styles.popTitle}>{`Day ${index + 1} · ${longDay(day.date)}`}</Text>
        </View>
        <Pressable style={styles.roundClose} onPress={onClose} hitSlop={8} accessibilityLabel="Close" testID="day-log-x">
          <ZIcon name="close" size={16} color={C.tSecondary} />
        </Pressable>
      </View>
      <View style={[z.rowBetween, styles.logHeadRow]}>
        <Text style={styles.popSub} testID="day-log-sub">
          {`${day.pairs.length} punch ${day.pairs.length === 1 ? 'pair' : 'pairs'} recorded${ongoing ? ` · ${ongoing} ongoing` : ''}`}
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
                  <Text style={styles.logPairTitle}>{`Punch pair ${i + 1}`}</Text>
                </View>
                <Chip label={open ? 'Ongoing' : 'Closed'} tone={open ? 'primary' : 'success'} outline={open} />
              </View>
              <View style={[z.rowCenter, { paddingTop: 10 }]}>
                <ClockIcon size={14} color={C.tMuted} />
                <Text style={[styles.logTime, { marginLeft: 6, width: 104 }]}>{`In ${p.inAt != null ? clock(p.inAt) : '—'}`}</Text>
                <Text style={[styles.logTime, !p.outAt && { color: C.tMuted, fontWeight: '400' }]}>{`Out ${p.outAt != null ? clock(p.outAt) : '—'}`}</Text>
                <View style={{ marginLeft: 6 }}>
                  {p.outAt != null ? (
                    <View style={styles.tick}>
                      <ZIcon name="check" size={9} color={C.success} strokeWidth={2.6} />
                    </View>
                  ) : (
                    <ClockIcon size={12} color={C.primaryDark} />
                  )}
                </View>
                <Text style={[styles.logHours, open && { color: C.primaryDark }]}>{open ? 'Ongoing' : p.inAt != null ? formatMinutes(pairMinutes(p)) : '—'}</Text>
              </View>
            </View>
          );
        })}
        <View style={styles.dayTotal}>
          <Text style={styles.dayTotalLabel}>Total for the day</Text>
          <Text style={styles.dayTotalValue} testID="day-log-day-total">
            {dayHours(day)}
          </Text>
        </View>
      </ZScroll>
      <SubmitButton title="Close" ready onPress={onClose} style={{ marginTop: 20 }} testID="day-log-close" />
    </Sheet>
  );
}

const styles = StyleSheet.create({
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
