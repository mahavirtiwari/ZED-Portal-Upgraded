import { BackHandler, Linking } from 'react-native';
import { isNetworkAvailable, zedDevice, type Ui } from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import { textsOf, type T } from '../content/texts';
import { openAssessment } from '../flows/login';
import type { AssessmentSummary } from '../portfolio';
import { syncNow } from '../sync/queue';

type Nav = { push: (name: string, params?: Record<string, unknown>) => void };

/** Typed to confirm removing everything while some of it is not synced (ClearDataSheet compares it, so not an Admin text). */
export const TYPE_TO_CONFIRM = 'CLEAR';

/** The legacy "update the app" question (SA/Login status 2). */
export function showUpdateAlert(ui: Ui, t: T) {
  ui.alert(
    null,
    t('login.flow.updateApp'),
    [
      { text: t('actions.update.exit'), onPress: () => BackHandler.exitApp(), style: 'cancel' },
      {
        text: t('actions.update.playStore'),
        onPress: () => {
          Linking.openURL('market://details?id=' + zedDevice().getAppInfo().packageName).catch(() => undefined);
          BackHandler.exitApp();
        },
      },
    ],
    false,
  );
}

/** "Open Milestone": downloads (or reads offline) the unit and opens its milestone page (the legacy company profile + dashboard). */
export async function openMilestone(app: SaApp, ui: Ui, nav: Nav, a: AssessmentSummary) {
  const t = textsOf(app.texts);
  const online = await isNetworkAvailable();
  if (online) ui.showLoading(t('actions.pleaseWait'));
  let out;
  try {
    out = await openAssessment(app, a, online);
  } finally {
    if (online) ui.hideLoading();
  }
  switch (out.kind) {
    case 'open':
      nav.push('AssessmentOptions', { userType: out.userType, allottedParamsAvailable: out.allottedParamsAvailable });
      syncNow(app).catch(() => undefined);
      break;
    case 'update':
      showUpdateAlert(ui, t);
      break;
    case 'alert':
      ui.showAlert(out.message);
      break;
    case 'toast':
      ui.toast(out.message, { long: true });
      break;
  }
}

/** The unit's address in the phone's map app (lat/long when the server has them). */
export function openMap(ui: Ui, t: T, address: string | null | undefined, latitude?: string | null, longitude?: string | null) {
  const q = latitude && longitude ? `${latitude},${longitude}` : (address ?? '').trim();
  if (!q) return ui.toast(t('actions.map.invalidAddress'));
  const url = latitude && longitude ? `geo:${q}?q=${q}` : 'geo:0,0?q=' + q.replace(/ /g, '+');
  Linking.openURL(url).catch(() => ui.showAlert(t('actions.map.failed')));
}
