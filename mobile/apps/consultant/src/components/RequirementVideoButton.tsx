import React from 'react';
import { Linking, Pressable, StyleSheet, Text, type StyleProp, type ViewStyle } from 'react-native';
import { colors, useUi } from '@zed/shared';
import { useT } from '../content/texts';

/** The Admin's requirement video, when set and a web address (http/https); else null (no button). */
export function requirementVideoUrl(url: string | null | undefined): string | null {
  const u = (url ?? '').trim();
  return /^https?:\/\/\S+$/i.test(u) ? u : null;
}

/**
 * 2026-11-08: the small play button next to a requirement's title when the Admin set a video for it (`videoUrl`);
 * tapping opens the video in the phone's browser / video app. Nothing is shown without a (web) video address.
 */
export function RequirementVideoButton({ url, code, style }: { url?: string | null; code?: string | null; style?: StyleProp<ViewStyle> }) {
  const ui = useUi();
  const t = useT();
  const video = requirementVideoUrl(url);
  if (!video) return null;
  const open = async () => {
    try {
      await Linking.openURL(video);
    } catch {
      ui.toast(t('video.openFailed'));
    }
  };
  return (
    <Pressable
      onPress={open}
      accessibilityRole="button"
      accessibilityLabel={t('video.watchButton')}
      hitSlop={8}
      style={({ pressed }) => [styles.button, pressed && styles.pressed, style]}
      testID={`req-video-${code ?? ''}`}
    >
      <Text style={styles.glyph}>▶</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  button: {
    width: 32,
    height: 32,
    borderRadius: 16,
    borderWidth: 1.5,
    borderColor: colors.appColor,
    alignItems: 'center',
    justifyContent: 'center',
    marginLeft: 8,
    flexShrink: 0,
  },
  pressed: { opacity: 0.6 },
  glyph: { color: colors.appColor, fontSize: 13, marginLeft: 2 },
});
