import { formatDate } from '@zed/shared';
import type { Attendance, AttendanceData, AttendanceType, AssessmentDetails } from './models';
import { parseDate } from './portfolio';

const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];

/**
 * Gson's Date format of this app's AssessorDataAccessObject: setDateFormat(DateFormat.FULL), i.e. the US full date and
 * medium time, "Saturday, October 24, 2026 at 7:17:00 PM" (local time).
 */
export function gsonDate(d: Date): string {
  return `${formatDate(d, 'EEEE')}, ${formatDate(d, 'MMMM')} ${d.getDate()}, ${d.getFullYear()} at ${formatDate(d, 'h:mm:ss a')}`;
}

/**
 * Reads what the legacy app wrote: the full date with or without the weekday and "at" (Android versions differ, and
 * newer ones put a narrow no-break space before AM/PM), or an ISO date.
 */
export function parseGsonDate(s: string | null | undefined): number {
  if (!s) return 0;
  const m = /([A-Za-z]+)\s+(\d{1,2}),\s*(\d{4})[,\s]*(?:at\s+)?(\d{1,2}):(\d{2})(?::(\d{2}))?\s*([AaPp])\.?\s*[Mm]/.exec(s);
  if (m) {
    const month = MONTHS.indexOf(m[1]!.toLowerCase());
    if (month >= 0) {
      let hour = Number(m[4]) % 12;
      if (m[7]!.toLowerCase() === 'p') hour += 12;
      return new Date(Number(m[3]), month, Number(m[2]), hour, Number(m[5]), Number(m[6] ?? 0)).getTime();
    }
  }
  const t = Date.parse(s);
  return Number.isNaN(t) ? 0 : t;
}

export const timeOf = (a: Attendance): number => parseGsonDate(a.time);

const day = (t: number) => formatDate(new Date(t), 'yyyy-MM-dd');
const today = () => formatDate(new Date(), 'yyyy-MM-dd');

/** Utils.fmtTime "h:mm a" / fmtDate "dd/MM/yyyy". */
export const formatTime = (t: number) => formatDate(new Date(t), 'h:mm a');
export const formatDay = (t: number) => formatDate(new Date(t), 'dd/MM/yyyy');

export function newAttendance(selfie: Attendance['selfie'], comments: string | null, type: AttendanceType, now = new Date()): Attendance {
  return { selfie, comments, time: gsonDate(now), attendanceType: type, isSubmitted: false };
}

const isToday = (a: Attendance) => day(timeOf(a)) === today();

// ------------------------------------------------------------------ punch pairs (03b / 03d: several pairs a day)

/** One punch in and its punch out (null while the pair is open). A punch out without a punch in has no in time. */
export type PunchPair = { inAt: number | null; outAt: number | null; inEntry: Attendance | null; outEntry: Attendance | null };

/** One day of the record: its pairs in order and the hours of the closed ones. */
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
  /** Every entry of the day is on the server. */
  synced: boolean;
};

const sorted = (list: Attendance[]) => [...list].sort((a, b) => timeOf(a) - timeOf(b));

/** The minutes of a closed pair. */
export const pairMinutes = (p: PunchPair) => (p.inAt != null && p.outAt != null ? Math.max(0, Math.floor((p.outAt - p.inAt) / 60000)) : 0);

/** "3h 44m" */
export const formatMinutes = (minutes: number) => `${Math.floor(minutes / 60)}h ${minutes % 60}m`;

/** The pairs of one day's entries: a punch in opens a pair, a punch out closes the day's open pair. */
export function pairsOf(entries: Attendance[]): PunchPair[] {
  const pairs: PunchPair[] = [];
  for (const a of sorted(entries)) {
    const t = timeOf(a);
    const open = pairs.length > 0 && pairs[pairs.length - 1]!.outAt == null && pairs[pairs.length - 1]!.inAt != null ? pairs[pairs.length - 1]! : null;
    if (a.attendanceType === 'LOGIN') pairs.push({ inAt: t, outAt: null, inEntry: a, outEntry: null });
    else if (open) {
      open.outAt = t;
      open.outEntry = a;
    } else pairs.push({ inAt: null, outAt: t, inEntry: null, outEntry: a });
  }
  return pairs;
}

/** The record by day, oldest first (pairs never run past midnight: a day's open pair stays open). */
export function attendanceDays(list: Attendance[]): AttendanceDay[] {
  const byDay = new Map<string, Attendance[]>();
  for (const a of sorted(list)) {
    const k = day(timeOf(a));
    byDay.set(k, [...(byDay.get(k) ?? []), a]);
  }
  return [...byDay.values()].map(entries => {
    const pairs = pairsOf(entries);
    const d = new Date(timeOf(entries[0]!));
    const ins = pairs.map(p => p.inAt).filter((t): t is number => t != null);
    const outs = pairs.map(p => p.outAt).filter((t): t is number => t != null);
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

/** Today's pairs. */
export const todayPairs = (d: AttendanceData | null | undefined): PunchPair[] => pairsOf(d?.attendanceList.filter(isToday) ?? []);

/** Today's open pair (punched in, not yet out). */
export const openPairToday = (d: AttendanceData | null | undefined): PunchPair | null => {
  const pairs = todayPairs(d);
  const last = pairs[pairs.length - 1];
  return last && last.inAt != null && last.outAt == null ? last : null;
};

/** The first punch in of today (AttendanceData.getLoginEntryToday). */
export const loginEntryToday = (d: AttendanceData | null | undefined) => d?.attendanceList.find(a => isToday(a) && a.attendanceType === 'LOGIN') ?? null;

/** Punched in today (once is enough: the sections stay unlocked for the day). */
export const isLoggedInToday = (d: AttendanceData | null | undefined) => loginEntryToday(d) != null;
/** Today's last punch closed its pair. */
export const isLoggedOutToday = (d: AttendanceData | null | undefined) => {
  const pairs = todayPairs(d);
  return pairs.length > 0 && pairs[pairs.length - 1]!.outAt != null;
};
/** isAttendanceDoneToday: punched in today and no pair left open. */
export const isAttendanceDoneToday = (d: AttendanceData | null | undefined) => isLoggedInToday(d) && openPairToday(d) == null;

/** The next punch: out when today's pair is open, else in. */
export const nextPunch = (d: AttendanceData | null | undefined): AttendanceType => (openPairToday(d) ? 'LOGOUT' : 'LOGIN');

/**
 * AttendanceData.addEntry: null when added, else the reason. Several pairs a day; a punch out closes today's open pair.
 * The screen shows the reason in the Admin's wording (punch.notPunchedOut / punch.notPunchedIn).
 */
export function addEntry(d: AttendanceData, a: Attendance): string | null {
  const open = openPairToday(d) != null;
  if (a.attendanceType === 'LOGIN' && open) return "You haven't punched out since last punch in";
  if (a.attendanceType === 'LOGOUT' && !open) return "You haven't punched in since last punch out";
  d.attendanceList.push(a);
  return null;
}

export const anyPendingData = (d: AttendanceData) => d.attendanceList.some(a => !a.isSubmitted);

/**
 * 2026-12-17 (the user: "Breaks stay allowed. On the milestone's last visit day, a punch-out before the closing meeting counts as
 * a break, not the end of the visit; the visit ends only with a punch-out after the closing meeting is held. The app says so when
 * they punch out early."): a punch-out now is such a break. The last visit day is the latest of the visit's dates the case carries
 * (BDS / HAP last day, visit date); none known: not marked. Technology upgradation (milestone 4) has no closing meeting.
 */
export function isEarlyPunchOut(
  d: Pick<AssessmentDetails, 'milestone' | 'isCloseMeetingSubmitted' | 'milestoneEnded' | 'companyProfile'> | null | undefined,
  now = new Date(),
): boolean {
  if (!d || d.milestone === 4 || d.isCloseMeetingSubmitted || d.milestoneEnded) return false;
  const p = d.companyProfile;
  const days = [p?.bdsToDate, p?.hapToDate, p?.saDate].map(x => parseDate(x)).filter((x): x is Date => !!x);
  if (!days.length) return false;
  const last = new Date(Math.max(...days.map(x => x.getTime())));
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  return today.getTime() >= new Date(last.getFullYear(), last.getMonth(), last.getDate()).getTime();
}
