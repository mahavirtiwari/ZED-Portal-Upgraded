import { zedDevice } from '../native';

/**
 * 2026-12-30 (the user: a picture showed 7 PM while it reached the server at 4 PM): the time printed on a picture is the phone's,
 * so no picture is taken while that time can be wrong. The old check only warned, and looked at "automatic time" alone, not at
 * the time zone:
 * - `zone`: the phone is not on Indian time (another time zone moves the printed time by hours);
 * - `auto`: the date and time are not set by the network;
 * - `wrong`: the clock differs from the server's by more than {@link CLOCK_LIMIT_MS}. The phone keeps the server's time of the last
 *   answer with its own running time since it was switched on, which no setting changes, so this works without internet too.
 */
export type ClockProblem = 'auto' | 'zone' | 'wrong';

/** Indian Standard Time, UTC+5:30. */
export const INDIA_OFFSET_MINUTES = 330;
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
export const CLOCK_LIMIT_MS = 10 * 60 * 1000;

/** The standard wording, by the text key's last part (the apps' own texts `autoTime.*`, editable in Admin → Texts). */
export const CLOCK_TEXTS: Readonly<Record<ClockProblem, { key: string; text: string }>> = {
  auto: { key: 'autoTime.notAutomatic', text: 'Your Date and Time settings are not set to Automatic Time zone. Please change and continue.' },
  zone: { key: 'autoTime.notIndian', text: 'Your phone is not on Indian time. Please set the time zone to India (GMT+05:30) and try again.' },
  wrong: {
    key: 'autoTime.wrong',
    text: "Your phone's time is not correct. Please connect to the internet, set the date and time to automatic, and try again.",
  },
};

export function phoneClockProblem(): ClockProblem | null {
  let clock;
  try {
    clock = zedDevice().getClock();
  } catch {
    return null; // the phone did not say: the server checks the picture's time
  }
  if (!clock) return null;
  if (clock.utcOffsetMinutes !== INDIA_OFFSET_MINUTES) return 'zone';
  if (!clock.autoTime) return 'auto';
  if (clock.serverTime > 0 && Math.abs(clock.now - clock.serverTime) > CLOCK_LIMIT_MS) return 'wrong';
  return null;
}

/** Keeps the server's time (an answer's Date header) for {@link phoneClockProblem}; anything unreadable is left out. */
export function noteServerTime(dateHeader: string | null | undefined): void {
  if (!dateHeader) return;
  const m = /(\d{1,2}) ([A-Za-z]{3}) (\d{4}) (\d{2}):(\d{2}):(\d{2}) GMT/.exec(dateHeader);
  const month = m ? MONTHS.indexOf(m[2]!) : -1;
  if (!m || month < 0) return;
  const ms = Date.UTC(Number(m[3]), month, Number(m[1]), Number(m[4]), Number(m[5]), Number(m[6]));
  try {
    zedDevice().noteServerTime(ms);
  } catch {
    // not fatal
  }
}
