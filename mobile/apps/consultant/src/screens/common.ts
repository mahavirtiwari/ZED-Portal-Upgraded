import { BackHandler } from 'react-native';
import { parseLegacyDate, phoneClockProblem, useUi } from '@zed/shared';
import { clockText } from '../photo/capture';
import type { T } from '../content/texts';

type Ui = ReturnType<typeof useUi>;

/** BaseActivity.showExitAlert: Yes goes to the home screen. */
export function showExitAlert(ui: Ui, t: T) {
  ui.alert(
    null,
    t('exit.confirm'),
    [
      { text: t('common.no'), style: 'cancel' },
      { text: t('common.yes'), onPress: () => BackHandler.exitApp() },
    ],
    false,
  );
}

/** The "Automatic Time" check of CompanyProfileActivity: OK goes back to the login. */
export function checkAutoTime(ui: Ui, t: T, toLogin: () => void): boolean {
  const problem = phoneClockProblem();
  if (!problem) return true;
  ui.alert(null, clockText(t, problem), [{ text: t('autoTime.ok'), onPress: toLogin }], false);
  return false;
}

export const MILLIS_PER_DAY = 24 * 60 * 60 * 1000;

/** "MM/dd/yyyy hh:mm:ss a" (Locale.US) of the SA date. */
export const saDateOf = (text: string | null | undefined) => (text ? parseLegacyDate(text) : null);

/** stripTimeFromDate: "MM/dd/yyyy", or the text itself when it cannot be read. */
export function stripTimeFromDate(text: string): string {
  const d = saDateOf(text);
  if (!d) return text;
  const two = (n: number) => String(n).padStart(2, '0');
  return `${two(d.getMonth() + 1)}/${two(d.getDate())}/${d.getFullYear()}`;
}

/**
 * 2026-12-04 (audit M6): a call that failed or was refused: the server's message (or the Admin text `fallback`) with
 * Retry and Cancel, instead of a page that silently stays as it was.
 */
export function showFailureWithRetry(ui: Ui, t: T, message: string | null | undefined, retry: () => void, fallback = 'messages.failedToSubmit') {
  ui.alert(
    null,
    message?.trim() ? message : t(fallback),
    [
      { text: t('common.cancel'), style: 'cancel' },
      { text: t('common.retry'), onPress: retry },
    ],
    true,
  );
}

/** The message of a thrown error that is worth showing: an HTTP status line is replaced by the Admin text. */
export const shownError = (e: unknown, t: T, fallback = 'messages.failedToSubmit'): string => {
  const m = e instanceof Error ? e.message : '';
  return !m || /^HTTP \d{3}\b/.test(m) || m === 'Empty response' || m === 'Invalid response from server' ? t(fallback) : m;
};
