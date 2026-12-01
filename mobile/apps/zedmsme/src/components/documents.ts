import { Linking } from 'react-native';
import { htmlToPlain, isAppTokenRefused, isNetworkAvailable, zedDevice, type Ui } from '@zed/shared';
import type { MsmeApp } from '../app/MsmeApp';

const FILE = /\.(pdf|jpe?g|png|docx?|xlsx?|pptx?|csv|txt)$/i;
const IMAGE = /\.(jpe?g|png)$/i;

/** A file name for the downloaded copy: the address's own name, else `{name}.pdf`. */
function fileNameFor(path: string, name: string) {
  const last = decodeURIComponent(path.split(/[?#]/)[0]?.split('/').pop() ?? '');
  if (FILE.test(last)) return last.replace(/[^\w.\- ]/g, '_');
  return name.replace(/[^\w\- ]/g, '_') + '.pdf';
}

/**
 * Msme/AppDocument answers 401 when it does not accept the app sign-in token; the native download then fails with
 * "HTTP 401" (ZedDeviceModule.downloadFile).
 */
export function isSignInRefused(e: unknown): boolean {
  const message = typeof e === 'object' && e !== null && 'message' in e ? String((e as { message: unknown }).message) : '';
  return /\bHTTP 401\b/.test(message);
}

/** An Admin text (Admin → Texts) as plain text: the app's built-in wording until the server's arrives. */
export function plainText(app: MsmeApp, key: string): string {
  const r = app.texts.get(key);
  return r ? htmlToPlain(r.html).trim() : '';
}

/**
 * New 2026-12-01: asks the mobile host once for a new sign-in token (Msme/RenewToken) after the portal refused the current
 * one for a certificate or report, and keeps it. True when there is a new token to try again with. Never signs out: the
 * mobile host answers a token it does not renew with its own text, not "sign-in has expired".
 */
export async function renewSignIn(app: MsmeApp): Promise<boolean> {
  const before = app.session.appToken;
  if (!before) return false;
  try {
    const r = await app.api.renewToken();
    const token = String(r.status) === '1' ? r.appToken?.trim() : null;
    if (!token || token === before) return false;
    await app.session.renewed(token);
    return app.session.appToken === token;
  } catch {
    return false;
  }
}

/**
 * Runs a call that sends the sign-in token to the portal; when the portal refuses the token (a download's "HTTP 401", a JSON
 * call's AppTokenRefusedError) the token is renewed once and the call made again.
 */
export async function withRenewedSignIn<T>(app: MsmeApp, call: () => Promise<T>): Promise<T> {
  try {
    return await call();
  } catch (e) {
    if (!(isSignInRefused(e) || isAppTokenRefused(e)) || !(await renewSignIn(app))) throw e;
    return call();
  }
}

/**
 * MyDocumentsActivity.openFile / MyCertificationsFragment.openPledgePdf: downloads the document with the sign-in token
 * (Msme/AppDocument) and opens it. A video or other web page (a guideline's link) opens in the browser.
 */
export async function openDocument(app: MsmeApp, ui: Ui, path: string, name: string) {
  const isFile = path === 'pledge' || FILE.test(path.split(/[?#]/)[0] ?? '');
  if (!isFile && /^https?:\/\//i.test(path)) {
    Linking.openURL(path).catch(() => ui.toast('No suitable application found to perform this action'));
    return;
  }
  if (!(await isNetworkAvailable())) return ui.toast('Network Unavailable', { long: true });
  const fileName = path === 'pledge' ? `Pledge_Certificate_${app.user?.MsmeDetails?.ZedId ?? ''}.pdf` : fileNameFor(path, name);
  ui.showLoading();
  try {
    const local = await withRenewedSignIn(app, () => zedDevice().downloadFile(app.api.documentUrl(path), fileName, app.session.appToken));
    if (fileName.toLowerCase().endsWith('.pdf')) zedDevice().openPdf(local, fileName);
    else if (IMAGE.test(fileName)) zedDevice().openImage(local);
    else ui.showAlert('This document can be opened from My Documents on the ZED portal.');
  } catch (e) {
    // 2026-12-01: a refused download never signs the user out. The 2026-11-14 check asked the portal's AppProfile, whose
    // refusal ended the session; where the portal could not read the mobile host's tokens at all (no shared key: every
    // certificate and report) each tap signed the user out and a new sign-in did not help. Now the token was renewed once
    // above (withRenewedSignIn); still refused, the user is told to sign in again (Admin text app.msme.documents.signInAgain).
    if (isSignInRefused(e)) ui.showAlert(plainText(app, 'app.msme.documents.signInAgain'));
    // New (2026-11-07): a document whose file is not on the server yet says so.
    else if (/HTTP 404/.test(e instanceof Error ? e.message : String(e))) ui.toast('This document is not available yet.', { long: true });
    else ui.toast('Unknown error occurred while downloading file', { long: true });
  } finally {
    ui.hideLoading();
  }
}
