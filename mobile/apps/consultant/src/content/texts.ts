import { useCallback, useSyncExternalStore } from 'react';
import { AppTexts, htmlToPlain } from '@zed/shared';
import { useSaOptional } from '../app/context';
import { BUILT_IN_TEXTS } from './builtInTexts';

/**
 * 2026-12-02 (the user: "all these can be configured in admin login"): every wording of the app's screens is an Admin
 * text ("Consultant app" in Admin → Texts, named "<page>: <item>", backend ContentCatalogue.Apps.cs). The standard wording is
 * builtInTexts.ts, generated from that catalogue (mobile/tools/gen-app-texts.py); never hard-code a screen text.
 */
export const APP_TEXTS = 'app.consultant.';

export type TextFields = Record<string, string | number | null | undefined>;

/** `t(key, fields)`: a text of this app by its key without the `app.consultant.` prefix. */
export type T = (key: string, fields?: TextFields) => string;

/** A text as plain text: the Admin's wording, else the standard one; empty when the Admin switched it off. */
export function appText(texts: AppTexts, key: string, fields?: TextFields): string {
  const r = texts.get(APP_TEXTS + key, fields);
  return r ? htmlToPlain(r.html).trim() : '';
}

/** `t` for code outside a component (pass `app.texts`). */
export const textsOf =
  (texts: AppTexts): T =>
  (key, fields) =>
    appText(texts, key, fields);

/** The standard wording alone (no app started, e.g. a component rendered alone in a test). */
const STANDARD = new AppTexts(null, BUILT_IN_TEXTS);
let started: AppTexts | null = null;

/** The started app's texts, for parts drawn outside SaAppProvider (the dialogs of ui.custom). Set by SaApp. */
export function setAppTexts(texts: AppTexts) {
  started = texts;
}

/**
 * `t(key, fields)` of a screen, re-rendered when newer Admin texts arrive. Outside SaAppProvider (ui.custom dialogs): the
 * started app's texts, else the standard wording.
 */
export function useT(): T {
  const texts = useSaOptional()?.texts ?? started ?? STANDARD;
  const revision = useSyncExternalStore(
    l => texts.subscribe(l),
    () => texts.getRevision(),
  );
  // eslint-disable-next-line react-hooks/exhaustive-deps
  return useCallback((key: string, fields?: TextFields) => appText(texts, key, fields), [texts, revision]);
}
