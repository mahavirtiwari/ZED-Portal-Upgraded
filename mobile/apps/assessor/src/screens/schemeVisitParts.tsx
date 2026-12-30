import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Pressable, StyleSheet, Text, View, type StyleProp, type ViewStyle } from 'react-native';
import { isNetworkAvailable, zedDevice, type useUi } from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import type { TextFields } from '../schemes/texts';
import { C, ZIcon, type IconName } from '../ui/zed';

/** Parts of the scheme visit screens (the earlier visit's and the one like a site assessment). */

export type T = (key: string, fields?: TextFields) => string;
type Ui = ReturnType<typeof useUi>;

/** Opens a document or photo of the application (downloaded with the sign-in token, as the reports); true once it is open. */
export async function openFile(app: SaApp, ui: Ui, t: T, applicationId: number, name: string, isPdf: boolean): Promise<boolean> {
  if (!(await isNetworkAvailable())) {
    ui.toast(t('answers.openOffline'), { long: true });
    return false;
  }
  ui.showLoading();
  try {
    const url = app.schemeApi.schemeDocumentUrl(app.assessor?.assessorId ?? '', applicationId, name);
    const local = await zedDevice().downloadFile(url, name, app.schemeToken);
    if (isPdf) zedDevice().openPdf(local, name);
    else zedDevice().openImage(local);
    return true;
  } catch {
    ui.toast(t('answers.openFailed'), { long: true });
    return false;
  } finally {
    ui.hideLoading();
  }
}

/**
 * The text of a box that saves itself: when the box is left, and also when its screen closes while it is being typed in. What was
 * typed stays shown until the saved value has it.
 */
export function useSavedText(saved: string, save: (text: string) => unknown) {
  const [typed, setTyped] = useState<string | null>(null);
  const now = useRef({ typed, saved, save, dirty: false });
  now.current.typed = typed;
  now.current.saved = saved;
  now.current.save = save;
  const commit = useCallback(() => {
    const c = now.current;
    if (c.typed === null || !c.dirty) return;
    c.dirty = false;
    if (c.typed.trim() !== c.saved.trim()) c.save(c.typed.trim());
  }, []);
  useEffect(() => {
    if (!now.current.dirty) setTyped(null);
  }, [saved]);
  useEffect(() => commit, [commit]);
  const onChangeText = useCallback((text: string) => {
    now.current.dirty = true;
    now.current.typed = text;
    setTyped(text);
  }, []);
  return { value: typed ?? saved, onChangeText, onBlur: commit };
}

/** The dark filled button of the visit; not ready it looks quiet but still answers with what is missing. */
export function DarkButton({ title, ready = true, outline, icon, onPress, style, testID }: { title: string; ready?: boolean; outline?: boolean; icon?: IconName; onPress: () => void; style?: StyleProp<ViewStyle>; testID?: string }) {
  const fg = !ready ? C.tSecondary : outline ? DARK : C.tInverse;
  return (
    <Pressable
      style={({ pressed }) => [s.button, outline ? s.outline : null, !ready && s.idle, pressed && { opacity: 0.85 }, style]}
      onPress={onPress}
      accessibilityRole="button"
      testID={testID}
    >
      {icon ? <ZIcon name={icon} size={18} color={fg} /> : null}
      <Text style={[s.text, { color: fg }, icon ? { marginLeft: 8 } : null]}>{title}</Text>
    </Pressable>
  );
}

export const DARK = '#22303D';

const s = StyleSheet.create({
  button: { minHeight: 50, borderRadius: 11, backgroundColor: DARK, borderWidth: 1.5, borderColor: DARK, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', paddingHorizontal: 14, paddingVertical: 8 },
  outline: { backgroundColor: C.surface },
  idle: { backgroundColor: C.divider, borderColor: C.divider },
  text: { fontSize: 15, fontWeight: '700', textAlign: 'center', flexShrink: 1 },
});
