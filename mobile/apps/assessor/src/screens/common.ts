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
