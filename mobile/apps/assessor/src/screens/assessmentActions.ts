import { BackHandler, Linking } from 'react-native';
import { isNetworkAvailable, zedDevice, type Ui } from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import { textsOf, type T } from '../content/texts';
import { openAssessment, UPDATE_APP } from '../flows/login';
import type { AssessmentSummary } from '../portfolio';
import { syncNow } from '../sync/queue';

type Nav = { push: (name: string, params?: Record<string, unknown>) => void };

/** Typed to confirm removing everything while some of it is not synced (compared, so not an Admin text). */
export const TYPE_TO_CONFIRM = 'CLEAR';

/**
 * 2026-11-18: "Clear data" section by section (ClearDataSheet; it replaces the one-step "Clean data", which was refused while
 * anything was unsent): the sheet's texts, from the Admin texts (actions.clear.*) since 2026-12-02. The same for an Onsite
 * certification and a surveillance visit.
 */
export const clearDataTexts = (t: T) => ({
  subtitle: t('actions.clear.subtitle'),
  unsyncedWarning: t('actions.clear.unsyncedWarning'),
  confirmText: t('actions.clear.confirmText'),
  understandLoss: t('actions.clear.understandLoss'),
  everythingTitle: t('actions.clear.everythingTitle'),
  everythingText: t('actions.clear.everythingText'),
  nothingKept: t('actions.clear.nothingKept'),
  cleaned: t('actions.clear.cleaned'),
  failed: t('actions.clear.failed'),
  sectionsCleared: (n: number) => (n === 1 ? t('actions.clear.sectionsCleared.one') : t('actions.clear.sectionsCleared.other', { Count: n })),
});

/** The legacy "update the app" question (SA/Login status 2). */
export function showUpdateAlert(ui: Ui, t: T) {
  ui.alert(
    null,
    UPDATE_APP,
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

/** "View": downloads (or reads offline) the unit and opens its workspace (the legacy company profile + steps). */
export async function viewAssessment(app: SaApp, ui: Ui, nav: Nav, a: AssessmentSummary) {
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
      nav.push('CompanyProfile', { userType: out.userType, allottedParamsAvailable: out.allottedParamsAvailable });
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
export function openMap(ui: Ui, address: string | null | undefined, latitude?: string | null, longitude?: string | null) {
  const q = latitude && longitude ? `${latitude},${longitude}` : (address ?? '').trim();
  if (!q) return ui.toast('Invalid Address');
  const url = latitude && longitude ? `geo:${q}?q=${q}` : 'geo:0,0?q=' + q.replace(/ /g, '+');
  Linking.openURL(url).catch(() => ui.showAlert('Failed to load given Address'));
}
