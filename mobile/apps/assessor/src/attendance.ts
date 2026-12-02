import { formatDate } from '@zed/shared';
import type { Attendance, AttendanceData, AttendanceType } from './models';
import type { T } from './content/texts';

/** Gson's Date format of AssessorDataAccessObject: "yyyy-MM-dd'T'HH:mm:ssXXX" (local time with its offset). */
export function gsonDate(d: Date): string {
  const off = -d.getTimezoneOffset();
  const sign = off >= 0 ? '+' : '-';
  const abs = Math.abs(off);
  const two = (n: number) => String(n).padStart(2, '0');
  return `${formatDate(d, 'yyyy-MM-dd')}T${formatDate(d, 'HH:mm:ss')}${sign}${two(Math.floor(abs / 60))}:${two(abs % 60)}`;
}

export const timeOf = (a: Attendance): number => {
  const t = Date.parse(a.time);
  return Number.isNaN(t) ? 0 : t;
};

const day = (t: number) => formatDate(new Date(t), 'yyyy-MM-dd');
const today = () => formatDate(new Date(), 'yyyy-MM-dd');

/** Utils.fmtTime "h:mm a" / fmtDate "dd/MM/yyyy". */
export const formatTime = (t: number) => formatDate(new Date(t), 'h:mm a');
export const formatDay = (t: number) => formatDate(new Date(t), 'dd/MM/yyyy');

export function newAttendance(selfie: Attendance['selfie'], type: AttendanceType, now = new Date()): Attendance {
  return { selfie, comments: null, time: gsonDate(now), attendanceType: type, isSubmitted: false };
}

export const latestEntry = (d: AttendanceData): Attendance | null =>
  d.attendanceList.reduce<Attendance | null>((best, a) => (best == null || timeOf(a) > timeOf(best) ? a : best), null);

export const isLatestEntryLogin = (d: AttendanceData) => latestEntry(d)?.attendanceType === 'LOGIN';
export const isLatestEntryLogout = (d: AttendanceData) => latestEntry(d)?.attendanceType === 'LOGOUT';

export function lastLoginEntry(d: AttendanceData): Attendance | null {
  const sorted = [...d.attendanceList].sort((a, b) => timeOf(a) - timeOf(b));
  return [...sorted].reverse().find(a => a.attendanceType === 'LOGIN') ?? null;
}

export function lastLogoutEntry(d: AttendanceData): Attendance | null {
  const sorted = [...d.attendanceList].sort((a, b) => timeOf(a) - timeOf(b));
  const last = [...sorted].reverse().find(a => a.attendanceType === 'LOGOUT') ?? null;
  const login = lastLoginEntry(d);
  return last == null || (login != null && timeOf(last) < timeOf(login)) ? null : last;
}

/** AttendanceData.addEntry: null when added, else the reason (the Admin's wording with `t`, else the standard one). */
export function addEntry(d: AttendanceData, a: Attendance, t?: T): string | null {
  if (a.attendanceType === 'LOGIN' && isLatestEntryLogin(d)) return t ? t('punch.notPunchedOut') : "You haven't punched out since last punch in";
  if (a.attendanceType === 'LOGOUT' && isLatestEntryLogout(d)) return t ? t('punch.notPunchedIn') : "You haven't punched in since last punch out";
  d.attendanceList.push(a);
  return null;
}

export const isTodaysEntry = (a: Attendance) => day(timeOf(a)) === today();
export const anyPendingData = (d: AttendanceData) => d.attendanceList.some(a => !a.isSubmitted);

/** AssessmentOptionsActivity: punched in today and not punched out since. */
export function isAttendanceTakenToday(d: AttendanceData | null | undefined): boolean {
  const latest = d ? latestEntry(d) : null;
  return latest != null && latest.attendanceType === 'LOGIN' && isTodaysEntry(latest);
}

export function isLoggedOutToday(d: AttendanceData | null | undefined): boolean {
  const latest = d ? latestEntry(d) : null;
  return latest != null && latest.attendanceType === 'LOGOUT';
}

// ------------------------------------------------------------------ punch pairs and days (22, day log as the consultant's 03d)

/** One punch in and its punch out (null while open). A punch out without a punch in has no in time. */
export type PunchPair = { inAt: number | null; outAt: number | null; inEntry: Attendance | null; outEntry: Attendance | null };

/** One day of the record: the pairs that started that day and their minutes. */
export type AttendanceDay = {
  /** Midnight of the day (local). */
  date: number;
  pairs: PunchPair[];
  /** Minutes of the closed pairs. */
  minutes: number;
  /** A pair of the day is still open. */
  ongoing: boolean;
  firstIn: number | null;
  lastOut: number | null;
  synced: boolean;
};

/** The minutes of a closed pair, or of an open one until `now` when given. */
export const pairMinutes = (p: PunchPair, now?: number) =>
  p.inAt != null && (p.outAt != null || now != null) ? Math.max(0, Math.floor(((p.outAt ?? now!) - p.inAt) / 60000)) : 0;

/** "3h 44m" */
export const formatMinutes = (minutes: number) => `${Math.floor(minutes / 60)}h ${minutes % 60}m`;

/** The pairs in time order: a punch in opens a pair, a punch out closes the open one (this app's rule: in, out, in, out). */
export function pairsOf(list: Attendance[]): PunchPair[] {
  const pairs: PunchPair[] = [];
  for (const a of [...list].sort((x, y) => timeOf(x) - timeOf(y))) {
    const t = timeOf(a);
    const last = pairs[pairs.length - 1];
    if (a.attendanceType === 'LOGIN') pairs.push({ inAt: t, outAt: null, inEntry: a, outEntry: null });
    else if (last && last.inAt != null && last.outAt == null) {
      last.outAt = t;
      last.outEntry = a;
    } else pairs.push({ inAt: null, outAt: t, inEntry: null, outEntry: a });
  }
  return pairs;
}

/** The record by day (the day a pair started), oldest first. */
export function attendanceDays(list: Attendance[]): AttendanceDay[] {
  const byDay = new Map<string, PunchPair[]>();
  for (const p of pairsOf(list)) {
    const k = day((p.inAt ?? p.outAt)!);
    byDay.set(k, [...(byDay.get(k) ?? []), p]);
  }
  return [...byDay.values()].map(pairs => {
    const d = new Date((pairs[0]!.inAt ?? pairs[0]!.outAt)!);
    const ins = pairs.map(p => p.inAt).filter((t): t is number => t != null);
    const outs = pairs.map(p => p.outAt).filter((t): t is number => t != null);
    const entries = pairs.flatMap(p => [p.inEntry, p.outEntry]).filter((a): a is Attendance => a != null);
    return {
      date: new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime(),
      pairs,
      minutes: pairs.reduce((m, p) => m + pairMinutes(p), 0),
      ongoing: pairs.some(p => p.inAt != null && p.outAt == null),
      firstIn: ins.length ? ins[0]! : null,
      lastOut: outs.length ? outs[outs.length - 1]! : null,
      synced: entries.every(a => a.isSubmitted),
    };
  });
}

/** The pairs started today. */
export const todayPairs = (d: AttendanceData | null | undefined): PunchPair[] => (d ? pairsOf(d.attendanceList).filter(p => day((p.inAt ?? p.outAt)!) === today()) : []);
