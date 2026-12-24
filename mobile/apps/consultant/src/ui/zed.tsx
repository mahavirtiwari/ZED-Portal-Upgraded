/**
 * The redesigned ZED Consultancy look: the layout of the consultant field-app screen mockups (390 x 844) with the app's
 * own green (res/values/colors.xml primary #45A5AD; the design's blue is not used). The building blocks are those of the
 * site assessor app's kit (apps/assessor/src/ui/zed.tsx) so both apps are drawn from the same parts.
 */
import React from 'react';
import { Dimensions, Keyboard, Pressable, ScrollView, StyleSheet, Text, View, type ScrollViewInstance, type ScrollViewProps, type StyleProp, type ViewStyle } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import Svg, { Circle, Defs, Line, LinearGradient, Path, Rect, Stop } from 'react-native-svg';
import { BrandLogo, useBrandTheme, VoiceInputButton, ZedTextInput, type BrandTheme, type ZedTextInputProps } from '@zed/shared';
import { useT } from '../content/texts';

export const C = {
  primary: '#45A5AD',
  primaryDark: '#23686E',
  /** End colour of the legacy gradient_background (#45A5AD to #37848A at 45 degrees). */
  primaryDeep: '#37848A',
  primaryLight: '#6FBDC3',
  accent: '#5BA53C',
  /** Page background: a light tint of the app colour (the brighter look). */
  bg: '#EEF6F7',
  surface: '#FFFFFF',
  muted: '#F1F3F6',
  border: '#D3D9E1',
  divider: '#E1E6EC',
  tPrimary: '#0B1621',
  tSecondary: '#2E3644',
  tMuted: '#5D6779',
  /** Text of a disabled control (deliberately quiet; not body text). */
  tDisabled: '#8A94A6',
  tInverse: '#FFFFFF',
  success: '#23873D',
  successBg: '#E4F5E8',
  warning: '#B45309',
  warningBg: '#FEF3C7',
  danger: '#C42B2B',
  dangerBg: '#FDECEC',
  info: '#1767A6',
  infoBg: '#E4F0FA',
  /** Chip and badge text: the dark shade of each chip's own colour (AA on its tint). */
  successText: '#1B6B31',
  warningText: '#92400E',
  dangerText: '#A32222',
  infoText: '#145A91',
  primaryBg: '#E3F2F3',
  /** Light app-colour lines: the progress track, outlined chips. */
  primaryTrack: '#D6EEF0',
  primaryEdge: '#A3D2D7',
  /** The legacy app's green (colors.xml "teal" #59A021), the end of the progress gradient. */
  green: '#59A021',
  heroOverlay: 'rgba(255,255,255,0.22)',
  heroSubText: '#FFFFFF',
} as const;

/** ZED certification levels: metal-tinted chips (the label an Admin text). ZED-X uses Gold's tint. */
export const LEVELS: Record<string, { labelKey: string; fg: string; bg: string }> = {
  bronze: { labelKey: 'ui.level.bronze', fg: '#8A5A2B', bg: '#F6E7D6' },
  silver: { labelKey: 'ui.level.silver', fg: '#5B6472', bg: '#ECEFF3' },
  gold: { labelKey: 'ui.level.gold', fg: '#9A6B10', bg: '#FBEFCE' },
  zedx: { labelKey: 'ui.level.zedx', fg: '#9A6B10', bg: '#FBEFCE' },
};

export const levelOf = (certification: string | null | undefined) => LEVELS[(certification ?? '').trim().toLowerCase()] ?? null;

export const images = {
  zedLogo: require('../assets/images/zed_logo.png'),
  zedMark: require('../assets/images/zed_mark.png'),
};

// ------------------------------------------------------------------ icons (the design's stroke icons, 24 x 24)

export type IconName =
  | 'home' | 'clipboard' | 'document' | 'user' | 'bell' | 'search' | 'plus' | 'check' | 'info' | 'close' | 'chevron-right'
  | 'chevron-down' | 'chevron-left' | 'lock' | 'phone' | 'mail' | 'calendar' | 'map-pin' | 'camera' | 'paperclip' | 'shield'
  | 'logout' | 'settings' | 'help' | 'flag' | 'edit' | 'arrow-right' | 'back' | 'sync' | 'users' | 'image' | 'video' | 'play' | 'upload'
  | 'award' | 'wifi-off' | 'alert';

export function ZIcon({ name, size = 20, color = C.tPrimary, strokeWidth = 1.8 }: { name: IconName; size?: number; color?: string; strokeWidth?: number }) {
  const sp = { fill: 'none', stroke: color, strokeWidth, strokeLinecap: 'round' as const, strokeLinejoin: 'round' as const };
  const p = (d: string, k: string) => <Path key={k} d={d} {...sp} />;
  const c = (cx: number, cy: number, r: number, k: string) => <Circle key={k} cx={cx} cy={cy} r={r} fill="none" stroke={color} strokeWidth={strokeWidth} />;
  const r = (x: number, y: number, w: number, h: number, k: string, rd = 2) => (
    <Rect key={k} x={x} y={y} width={w} height={h} rx={rd} ry={rd} fill="none" stroke={color} strokeWidth={strokeWidth} />
  );
  const l = (x1: number, y1: number, x2: number, y2: number, k: string) => (
    <Line key={k} x1={x1} y1={y1} x2={x2} y2={y2} stroke={color} strokeWidth={strokeWidth} strokeLinecap="round" />
  );
  const parts: Record<IconName, React.ReactNode[]> = {
    home: [p('M3 11l9-8 9 8', 'a'), p('M5 10v10h14V10', 'b'), p('M9 20v-6h6v6', 'c')],
    clipboard: [r(6, 4, 12, 17, 'a'), r(9, 2, 6, 4, 'b', 1), l(9, 11, 15, 11, 'c'), l(9, 15, 15, 15, 'd')],
    document: [p('M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z', 'a'), p('M14 2v6h6', 'b'), l(9, 13, 15, 13, 'c'), l(9, 17, 13, 17, 'd')],
    user: [c(12, 8, 4, 'a'), p('M4 21c0-4 4-7 8-7s8 3 8 7', 'b')],
    bell: [p('M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9', 'a'), p('M10 21a2 2 0 0 0 4 0', 'b')],
    search: [c(11, 11, 7, 'a'), l(21, 21, 16.5, 16.5, 'b')],
    plus: [l(12, 5, 12, 19, 'a'), l(5, 12, 19, 12, 'b')],
    check: [p('M20 6L9 17l-5-5', 'a')],
    info: [c(12, 12, 9, 'a'), l(12, 11, 12, 16, 'b'), l(12, 8, 12, 8.2, 'c')],
    close: [l(18, 6, 6, 18, 'a'), l(6, 6, 18, 18, 'b')],
    'chevron-right': [p('M9 6l6 6-6 6', 'a')],
    'chevron-down': [p('M6 9l6 6 6-6', 'a')],
    'chevron-left': [p('M15 6l-6 6 6 6', 'a')],
    lock: [r(4, 11, 16, 10, 'a'), p('M8 11V7a4 4 0 0 1 8 0v4', 'b')],
    phone: [p('M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6A19.79 19.79 0 0 1 2.12 4.18 2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72c.13.96.36 1.9.7 2.81a2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45c.91.34 1.85.57 2.81.7A2 2 0 0 1 22 16.92z', 'a')],
    mail: [r(3, 5, 18, 14, 'a'), p('M3 7l9 6 9-6', 'b')],
    calendar: [r(3, 5, 18, 16, 'a'), l(3, 10, 21, 10, 'b'), l(8, 3, 8, 7, 'c'), l(16, 3, 16, 7, 'd')],
    'map-pin': [p('M12 22s7-7.5 7-13a7 7 0 0 0-14 0c0 5.5 7 13 7 13z', 'a'), c(12, 9, 2.5, 'b')],
    camera: [p('M3 8a2 2 0 0 1 2-2h2l1.5-2h7L17 6h2a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z', 'a'), c(12, 13, 4, 'b')],
    paperclip: [p('M21 12.5l-8.5 8.5a5 5 0 0 1-7-7l9-9a3.5 3.5 0 0 1 5 5l-9 9a2 2 0 0 1-3-3l8-8', 'a')],
    shield: [p('M12 3l8 3v6c0 5-3.5 8.5-8 9-4.5-.5-8-4-8-9V6l8-3z', 'a')],
    logout: [p('M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4', 'a'), p('M16 17l5-5-5-5', 'b'), l(21, 12, 9, 12, 'c')],
    settings: [
      c(12, 12, 3, 'a'),
      p('M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51', 'b'),
    ],
    help: [c(12, 12, 9, 'a'), p('M9.1 9a3 3 0 0 1 5.8 1c0 2-3 3-3 3', 'b'), l(12, 17, 12, 17.01, 'c')],
    flag: [p('M4 22V4', 'a'), p('M4 4h12l-2 4 2 4H4', 'b')],
    edit: [p('M11 4H5a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2h13a2 2 0 0 0 2-2v-6', 'a'), p('M18.5 2.5a2.121 2.121 0 1 1 3 3L12 15l-4 1 1-4z', 'b')],
    'arrow-right': [l(5, 12, 19, 12, 'a'), p('M13 6l6 6-6 6', 'b')],
    back: [l(19, 12, 5, 12, 'a'), p('M11 6l-6 6 6 6', 'b')],
    sync: [p('M21 12a9 9 0 1 1-3-6.7L21 8', 'a'), p('M21 3v5h-5', 'b'), p('M3 12a9 9 0 0 0 15 6.7L3 16', 'c'), p('M3 21v-5h5', 'd')],
    users: [c(9, 8, 4, 'a'), p('M2 21c0-3.5 3-6 7-6s7 2.5 7 6', 'b'), c(17, 7, 3, 'c'), p('M22 19c0-2.8-2.2-5-5-5', 'd')],
    image: [r(3, 4, 18, 16, 'a', 2), c(8.5, 9.5, 1.5, 'b'), p('M21 16l-5-5-9 9', 'c')],
    video: [r(2, 6, 14, 12, 'a', 2), p('M16 10l6-4v12l-6-4z', 'b')],
    play: [p('M7 4l13 8-13 8z', 'a')],
    upload: [p('M20 16.6A5 5 0 0 0 18 7h-1.3A8 8 0 1 0 4 15.3', 'a'), p('M12 12v9', 'b'), p('M8 16l4-4 4 4', 'c')],
    award: [c(12, 8, 6, 'a'), p('M8.2 12.7L7 22l5-3 5 3-1.2-9.3', 'b')],
    'wifi-off': [l(2, 2, 22, 22, 'a'), p('M8.5 16.4a5 5 0 0 1 7 0', 'b'), p('M5 12.9a10 10 0 0 1 5.2-2.7', 'c'), p('M19 12.9a10 10 0 0 0-2.4-1.7', 'd'), p('M1.4 9a15 15 0 0 1 4.3-2.7', 'e'), p('M10.7 5.1A15 15 0 0 1 22.6 9', 'f'), l(12, 20, 12.01, 20, 'g')],
    alert: [p('M10.3 3.9L1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z', 'a'), l(12, 9, 12, 13, 'b'), l(12, 17, 12.01, 17, 'c')],
  };
  return (
    <Svg width={size} height={size} viewBox="0 0 24 24">
      {parts[name]}
    </Svg>
  );
}

// ------------------------------------------------------------------ frame, headers, tabs

/** The page: the design's light grey background, safe-area aware. */
/**
 * The on-screen keyboard's height while it is open, else 0. The app draws edge to edge (Android 15 and later), so the
 * window no longer shrinks for the keyboard (adjustResize): the pages make room for it themselves.
 */
export function useKeyboardHeight(): number {
  const [height, setHeight] = React.useState(0);
  React.useEffect(() => {
    // From the keyboard's top edge to the bottom of the screen: the reported height leaves out the navigation bar.
    const show = Keyboard.addListener('keyboardDidShow', e =>
      setHeight(Math.max(e.endCoordinates.height, Dimensions.get('screen').height - e.endCoordinates.screenY)),
    );
    const hide = Keyboard.addListener('keyboardDidHide', () => setHeight(0));
    return () => {
      show.remove();
      hide.remove();
    };
  }, []);
  return height;
}

/**
 * 2026-12-04: room for the phone's navigation bar (the app draws under it) below a bottom bar or a page's last item; 0
 * while the keyboard is open (the page then stops above the keyboard, see `Page`).
 */
export function useBottomInset(): number {
  const insets = useSafeAreaInsets();
  const keyboard = useKeyboardHeight();
  return keyboard ? 0 : insets.bottom;
}

/** Room left below the focused field when it is scrolled above the keyboard. */
const FIELD_MARGIN = 24;

/**
 * ScrollView of the pages: when the keyboard opens (the page has made room for it, see `Page`), the focused field of this
 * scroll view is scrolled into view. A field of another scroll view (a page lower in the stack) is left alone.
 */
export const ZScroll = React.forwardRef<ScrollViewInstance, ScrollViewProps>(function ZScroll({ onScroll, onLayout, ...props }, ref) {
  const inner = React.useRef<ScrollViewInstance>(null);
  const offset = React.useRef(0);
  const visible = React.useRef(0);
  React.useImperativeHandle(ref, () => inner.current as ScrollViewInstance);
  const pending = React.useRef(false);
  const reveal = React.useCallback(() => {
    if (!pending.current) return;
    pending.current = false;
    const input = ZedTextInput.State.currentlyFocusedInput() as unknown as { measureLayout?: Function } | null;
    const content = (inner.current as unknown as { getInnerViewRef?: () => unknown } | null)?.getInnerViewRef?.();
    if (!input?.measureLayout || !content) return;
    input.measureLayout(
      content,
      (_x: number, y: number, _w: number, h: number) => {
        const bottom = y + h + FIELD_MARGIN;
        if (bottom > offset.current + visible.current) inner.current?.scrollTo({ y: bottom - visible.current, animated: true });
        else if (y < offset.current) inner.current?.scrollTo({ y: Math.max(0, y - FIELD_MARGIN), animated: true });
      },
      () => undefined,
    );
  }, []);
  React.useEffect(() => {
    // Once the page has made room for the keyboard (the next layout of this scroll view), else shortly after.
    const sub = Keyboard.addListener('keyboardDidShow', () => {
      pending.current = true;
      setTimeout(reveal, 300);
    });
    return () => sub.remove();
  }, [reveal]);
  return (
    <ScrollView
      keyboardShouldPersistTaps="handled"
      scrollEventThrottle={16}
      {...props}
      ref={inner}
      onScroll={e => {
        offset.current = e.nativeEvent.contentOffset.y;
        onScroll?.(e);
      }}
      onLayout={e => {
        visible.current = e.nativeEvent.layout.height;
        onLayout?.(e);
        reveal();
      }}
    />
  );
});

/** A page: its content (scroll views, the bottom bar) stays above the keyboard, the focused field scrolled into view. */
export function Page({ children, testID, style }: { children: React.ReactNode; testID?: string; style?: StyleProp<ViewStyle> }) {
  const keyboard = useKeyboardHeight();
  return (
    <View style={[s.page, style, keyboard ? { paddingBottom: keyboard } : null]} testID={testID}>
      {children}
    </View>
  );
}

/**
 * The legacy app's gradient_background (res/drawable: 45 degrees, primary #45A5AD to #37848A) behind its parent; the
 * parent clips it (overflow hidden) to its own corners.
 */
export function GradientFill() {
  // Drawn at the parent's measured size: a percentage-sized Svg keeps the size of its first layout.
  const [size, setSize] = React.useState<{ w: number; h: number } | null>(null);
  // 2026-11-15: the Admin's theme (Admin → Settings → Branding) runs mid to dark; every header is drawn on this fill,
  // whose own background covers the header's fixed colour until the gradient is measured.
  const theme = useBrandTheme();
  return (
    <View
      style={[StyleSheet.absoluteFill, theme && { backgroundColor: theme.mid }]}
      pointerEvents="none"
      onLayout={e => setSize({ w: e.nativeEvent.layout.width, h: e.nativeEvent.layout.height })}>
      {size ? (
        <Svg width={size.w} height={size.h}>
          <Defs>
            <LinearGradient id="zedGradient" x1="0" y1="1" x2="1" y2="0">
              <Stop offset="0" stopColor={theme?.mid ?? C.primary} />
              <Stop offset="1" stopColor={theme?.dark ?? C.primaryDeep} />
            </LinearGradient>
          </Defs>
          <Rect x="0" y="0" width={size.w} height={size.h} fill="url(#zedGradient)" />
        </Svg>
      ) : null}
    </View>
  );
}

/** Hero header in the app colour (hero_header, with the legacy gradient): back arrow, title, subtitle, and the ZED mark or a bell with a count. */
export function HeroHeader({
  title,
  subtitle,
  onBack,
  bell,
  onBell,
  right,
  children,
  testID,
}: {
  title: string;
  subtitle?: string | null;
  onBack?: () => void;
  /** Number of unread notifications (0 hides the dot); undefined shows the ZED mark. */
  bell?: number;
  onBell?: () => void;
  right?: React.ReactNode;
  children?: React.ReactNode;
  testID?: string;
}) {
  const insets = useSafeAreaInsets();
  const t = useT();
  return (
    <View style={[s.hero, { paddingTop: insets.top + 14 }]} testID={testID}>
      <GradientFill />
      <View style={s.heroRow}>
        {onBack ? (
          <Pressable onPress={onBack} hitSlop={12} style={{ marginRight: 10 }} testID="header-back" accessibilityLabel={t('common.back')}>
            <ZIcon name="back" size={26} color={C.tInverse} />
          </Pressable>
        ) : null}
        <View style={{ flex: 1 }}>
          <Text style={s.heroTitle} testID="header-title">
            {title}
          </Text>
          {subtitle ? (
            <Text style={s.heroSub} testID="header-subtitle">
              {subtitle}
            </Text>
          ) : null}
        </View>
        {right ??
          (bell !== undefined ? (
            <Pressable style={s.bell} onPress={onBell} testID="header-bell" accessibilityLabel={t('ui.header.notifications')}>
              <ZIcon name="bell" size={26} color={C.tInverse} />
              {bell > 0 ? (
                <View style={s.bellDot}>
                  <Text style={s.bellDotText}>{bell > 9 ? '9+' : bell}</Text>
                </View>
              ) : null}
            </Pressable>
          ) : (
            <ZedMark size={34} />
          ))}
      </View>
      {children}
    </View>
  );
}

/** Header with a large title (plain_header without back) for the tab pages, in the app colour with the legacy gradient. */
export function PlainHeader({ title, subtitle, right, testID }: { title: string; subtitle?: string | null; right?: React.ReactNode; testID?: string }) {
  const insets = useSafeAreaInsets();
  return (
    <View style={[s.plain, { paddingTop: insets.top + 16 }]} testID={testID}>
      <GradientFill />
      <View style={{ flex: 1 }}>
        <Text style={s.plainTitle} testID="header-title">
          {title}
        </Text>
        {subtitle ? <Text style={s.plainSub}>{subtitle}</Text> : null}
      </View>
      {right}
    </View>
  );
}

/** The ZED mark on a white disc; 2026-11-15: the Admin's logo when there is one (the mark when it fails to load). */
export function ZedMark({ size = 34 }: { size?: number }) {
  return (
    <View style={[s.mark, { width: size, height: size, borderRadius: size / 2 }]}>
      <BrandLogo fallback={images.zedMark} style={{ width: size - 4, height: size - 4, borderRadius: (size - 4) / 2 }} testID="header-logo" />
    </View>
  );
}

export type TabKey = 'home' | 'assessments' | 'reports' | 'profile';
const TABS: { key: TabKey; icon: IconName; labelKey: string }[] = [
  { key: 'home', icon: 'home', labelKey: 'tabs.home' },
  { key: 'assessments', icon: 'clipboard', labelKey: 'tabs.cases' },
  { key: 'reports', icon: 'document', labelKey: 'tabs.reports' },
  { key: 'profile', icon: 'user', labelKey: 'tabs.profile' },
];

export function BottomTabs({ active, onChange }: { active: TabKey; onChange: (t: TabKey) => void }) {
  const insets = useSafeAreaInsets();
  const theme = useBrandTheme();
  const t = useT();
  return (
    <View style={[s.tabs, { paddingBottom: Math.max(insets.bottom, 8) }]}>
      {TABS.map(tab => {
        const on = tab.key === active;
        const color = on ? (theme?.mid ?? C.primary) : C.tMuted;
        return (
          <Pressable key={tab.key} style={s.tab} onPress={() => onChange(tab.key)} testID={`tab-${tab.key}`} accessibilityRole="tab" accessibilityState={{ selected: on }}>
            <ZIcon name={tab.icon} size={22} color={color} />
            <Text style={[s.tabLabel, { color }]}>{t(tab.labelKey)}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

// ------------------------------------------------------------------ cards, buttons, inputs

export function Card({ children, style, onPress, testID }: { children: React.ReactNode; style?: StyleProp<ViewStyle>; onPress?: () => void; testID?: string }) {
  if (onPress)
    return (
      <Pressable style={[s.card, style]} onPress={onPress} testID={testID}>
        {children}
      </Pressable>
    );
  return (
    <View style={[s.card, style]} testID={testID}>
      {children}
    </View>
  );
}

export type ButtonVariant = 'primary' | 'secondary' | 'outline' | 'danger' | 'dangerOutline' | 'ghost';

export function ZButton({
  title,
  onPress,
  variant = 'primary',
  disabled,
  icon,
  small,
  style,
  testID,
}: {
  title: string;
  onPress?: () => void;
  variant?: ButtonVariant;
  disabled?: boolean;
  icon?: IconName;
  small?: boolean;
  style?: StyleProp<ViewStyle>;
  testID?: string;
}) {
  const v = buttonColours(variant, useBrandTheme());
  return (
    <Pressable
      style={({ pressed }) => [
        s.button,
        small && s.buttonSmall,
        { backgroundColor: v.bg, borderColor: v.border },
        disabled && s.buttonDisabled,
        pressed && !disabled && { opacity: 0.85 },
        style,
      ]}
      onPress={disabled ? undefined : onPress}
      disabled={disabled}
      accessibilityRole="button"
      accessibilityState={{ disabled: !!disabled }}
      testID={testID}
    >
      {icon ? <ZIcon name={icon} size={small ? 16 : 18} color={disabled ? C.tMuted : v.fg} /> : null}
      <Text style={[s.buttonText, small && { fontSize: 14 }, { color: disabled ? C.tMuted : v.fg }, icon ? { marginLeft: 8 } : null]}>{title}</Text>
    </Pressable>
  );
}

/** The full-width submit button: grey until the form is complete but still tappable, so the checks can say what is missing. */
export function SubmitButton({ title, ready, onPress, style, testID }: { title: string; ready: boolean; onPress: () => void; style?: StyleProp<ViewStyle>; testID?: string }) {
  // 2026-11-15: in the Admin's theme when ready (mid).
  const theme = useBrandTheme();
  return (
    <Pressable style={({ pressed }) => [s.submit, theme && { backgroundColor: theme.mid }, !ready && s.submitIdle, pressed && { opacity: 0.85 }, style]} onPress={onPress} accessibilityRole="button" testID={testID}>
      <Text style={[s.submitText, !ready && { color: C.tDisabled }]}>{title}</Text>
    </Pressable>
  );
}

/** 2026-11-15: the primary and outline buttons in the Admin's theme (mid; dark text on the outline); the rest as they are. */
function buttonColours(variant: ButtonVariant, theme: BrandTheme | null): { bg: string; fg: string; border: string } {
  if (theme && variant === 'primary') return { bg: theme.mid, fg: C.tInverse, border: theme.mid };
  if (theme && variant === 'outline') return { bg: C.surface, fg: theme.dark, border: theme.mid };
  return BUTTONS[variant];
}

const BUTTONS: Record<ButtonVariant, { bg: string; fg: string; border: string }> = {
  primary: { bg: C.primary, fg: C.tInverse, border: C.primary },
  secondary: { bg: C.accent, fg: C.tInverse, border: C.accent },
  outline: { bg: C.surface, fg: C.primaryDark, border: C.primary },
  danger: { bg: C.danger, fg: C.tInverse, border: C.danger },
  dangerOutline: { bg: C.surface, fg: C.danger, border: C.border },
  ghost: { bg: C.surface, fg: C.tPrimary, border: C.border },
};

export function Field({
  label,
  icon,
  right,
  error,
  testID,
  style,
  required,
  voice,
  ...input
}: ZedTextInputProps & {
  label?: string;
  icon?: IconName;
  right?: React.ReactNode;
  error?: string | null;
  testID?: string;
  style?: StyleProp<ViewStyle>;
  required?: boolean;
  /** 2026-12-14 (the product owner): voice typing in a one-line text box too (names, designations); comment boxes always have it. */
  voice?: boolean;
}) {
  // Boxes that save when left (onBlur) also save after voice typing, with the new text (the render after it).
  const [dictated, setDictated] = React.useState(0);
  const blurRef = React.useRef(input.onBlur);
  blurRef.current = input.onBlur;
  React.useEffect(() => {
    if (dictated) blurRef.current?.({} as never);
  }, [dictated]);
  return (
    <View style={[{ marginBottom: 14 }, style]}>
      {label ? (
        <Text style={s.fieldLabel}>
          {label.toUpperCase()}
          {/* 2026-12-04: a mandatory field shows a red star. */}
          {required ? <Text style={{ color: C.danger }}> *</Text> : null}
        </Text>
      ) : null}
      <View style={[s.field, input.multiline ? s.fieldTop : null, error ? { borderColor: C.danger } : null, input.editable === false && { backgroundColor: C.muted }]}>
        {icon ? (
          <View style={input.multiline ? s.fieldIconTop : null}>
            <ZIcon name={icon} size={18} color={C.tMuted} />
          </View>
        ) : null}
        <ZedTextInput placeholderTextColor={C.tMuted} {...input} style={[s.fieldInput, icon ? { marginLeft: 10 } : null, input.multiline ? s.fieldMulti : null]} testID={testID} />
        {/* 2026-11-21: voice typing in every comment box (multiline, editable). */}
        {(input.multiline || voice) && input.editable !== false && input.onChangeText ? (
          <VoiceInputButton value={input.value ?? ''} onChangeText={text => (input.onChangeText?.(text), setDictated(n => n + 1))} maxLength={input.maxLength} style={input.multiline ? s.fieldVoice : s.fieldVoiceLine} testID={testID} />
        ) : null}
        {right}
      </View>
      {error ? <Text style={s.fieldError}>{error}</Text> : null}
    </View>
  );
}

// ------------------------------------------------------------------ badges, chips, labels

export type Tone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'primary';
/** Solid badges (the brighter look); neutral ones stay quiet. */
const TONES: Record<Tone, { bg: string; fg: string }> = {
  neutral: { bg: C.muted, fg: C.tSecondary },
  info: { bg: C.info, fg: C.tInverse },
  success: { bg: C.success, fg: C.tInverse },
  warning: { bg: C.warning, fg: C.tInverse },
  danger: { bg: C.danger, fg: C.tInverse },
  primary: { bg: C.primary, fg: C.tInverse },
};

export function Badge({ label, tone = 'neutral', small, testID }: { label: string; tone?: Tone; small?: boolean; testID?: string }) {
  const t = TONES[tone];
  return (
    <View style={[s.badge, small && s.badgeSmall, { backgroundColor: t.bg }]} testID={testID}>
      <Text style={[s.badgeText, small && { fontSize: 11 }, { color: t.fg }]}>{label}</Text>
    </View>
  );
}

export function LevelBadge({ certification, small }: { certification: string | null | undefined; small?: boolean }) {
  const t = useT();
  const lv = levelOf(certification);
  if (!lv) return null;
  return (
    <View style={[s.badge, small && s.badgeSmall, { backgroundColor: lv.bg }]} testID="level-badge">
      <Text style={[s.badgeText, small && { fontSize: 11 }, { color: lv.fg }]}>{t(lv.labelKey)}</Text>
    </View>
  );
}

export function Chip({ label, active, onPress, testID }: { label: string; active?: boolean; onPress?: () => void; testID?: string }) {
  const on = useBrandTheme()?.mid ?? C.primary;
  return (
    <Pressable style={[s.chip, active && { backgroundColor: on, borderColor: on }]} onPress={onPress} testID={testID}>
      <Text style={[s.chipText, active && { color: C.tInverse }]}>{label}</Text>
    </Pressable>
  );
}

export function SectionLabel({ label, brand, right, style }: { label: string; brand?: boolean; right?: React.ReactNode; style?: StyleProp<ViewStyle> }) {
  return (
    <View style={[s.sectionRow, style]}>
      <Text style={[s.sectionLabel, brand && { color: C.primary }]}>{label.toUpperCase()}</Text>
      {right}
    </View>
  );
}

/** Progress: the app colour running into the legacy green (a single `color` draws it flat). */
export function ProgressBar({ value, color, height = 8 }: { value: number; color?: string; height?: number }) {
  const v = Math.max(0, Math.min(1, value));
  const [width, setWidth] = React.useState(0);
  // 2026-11-15: the Admin's theme runs mid into its accent (today: the app colour into green).
  const theme = useBrandTheme();
  const fill = Math.round(width * v);
  return (
    <View style={{ height, borderRadius: height / 2, backgroundColor: C.primaryTrack, overflow: 'hidden' }} onLayout={e => setWidth(e.nativeEvent.layout.width)}>
      {color ? (
        <View style={{ width: `${v * 100}%`, height, borderRadius: height / 2, backgroundColor: color }} />
      ) : fill > 0 ? (
        <Svg width={fill} height={height}>
          <Defs>
            <LinearGradient id="zedProgress" x1="0" y1="0" x2="1" y2="0">
              <Stop offset="0" stopColor={theme?.mid ?? C.primary} />
              <Stop offset="1" stopColor={theme?.accent ?? C.green} />
            </LinearGradient>
          </Defs>
          <Rect x="0" y="0" width={fill} height={height} rx={height / 2} fill="url(#zedProgress)" />
        </Svg>
      ) : null}
    </View>
  );
}

/**
 * 2026-12-07 (approved colours): a progress ring, the app colour running into the theme's accent on a light track,
 * with its label (the percentage) in the middle.
 */
export function ProgressRing({ value, size = 84, stroke = 9, label, testID }: { value: number; size?: number; stroke?: number; label: string; testID?: string }) {
  const v = Math.max(0, Math.min(1, value));
  const theme = useBrandTheme();
  const r = (size - stroke) / 2;
  const length = 2 * Math.PI * r;
  return (
    <View style={{ width: size, height: size, alignItems: 'center', justifyContent: 'center' }}>
      <Svg width={size} height={size} style={{ position: 'absolute', transform: [{ rotate: '-90deg' }] }}>
        <Defs>
          <LinearGradient id="zedRing" x1="0" y1="0" x2="1" y2="1">
            <Stop offset="0" stopColor={theme?.mid ?? C.primary} />
            <Stop offset="1" stopColor={theme?.accent ?? C.green} />
          </LinearGradient>
        </Defs>
        <Circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke={C.primaryTrack} strokeWidth={stroke} />
        {v > 0 ? (
          <Circle cx={size / 2} cy={size / 2} r={r} fill="none" stroke="url(#zedRing)" strokeWidth={stroke} strokeLinecap="round"
            strokeDasharray={`${length} ${length}`} strokeDashoffset={length * (1 - v)} />
        ) : null}
      </Svg>
      <Text style={{ fontSize: 22, fontWeight: '800', color: C.primaryDark }} testID={testID}>{label}</Text>
    </View>
  );
}

export function Avatar({ name, size = 44, color = C.primary }: { name: string; size?: number; color?: string }) {
  const initials = name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map(p => p[0]!.toUpperCase())
    .join('');
  return (
    <View style={{ width: size, height: size, borderRadius: size / 2, backgroundColor: color, alignItems: 'center', justifyContent: 'center' }}>
      <Text style={{ color: C.tInverse, fontWeight: '700', fontSize: size * 0.38 }}>{initials}</Text>
    </View>
  );
}

/** Centred empty-state block: tinted icon well, headline, guidance and an optional call to action. */
export function EmptyState({ icon, headline, lines, cta, onCta, testID }: { icon: IconName; headline: string; lines: string[]; cta?: string; onCta?: () => void; testID?: string }) {
  return (
    <View style={s.empty} testID={testID}>
      <View style={s.emptyWell}>
        <ZIcon name={icon} size={36} color={C.primary} />
      </View>
      <Text style={s.emptyHeadline}>{headline}</Text>
      {lines.map((l, i) => (
        <Text key={i} style={s.emptyLine}>
          {l}
        </Text>
      ))}
      {cta ? <ZButton title={cta} onPress={onCta} style={{ marginTop: 16, alignSelf: 'center', minWidth: 200 }} testID={testID ? `${testID}-cta` : undefined} /> : null}
    </View>
  );
}

/** Info / warning strip (tinted, with an icon). */
/** Notes and status strips keep soft tints (the badges are solid). */
const SOFT_TONES: Record<Tone, { bg: string; fg: string }> = {
  neutral: { bg: C.muted, fg: C.tSecondary },
  info: { bg: C.infoBg, fg: C.infoText },
  success: { bg: C.successBg, fg: C.successText },
  warning: { bg: C.warningBg, fg: C.warningText },
  danger: { bg: C.dangerBg, fg: C.dangerText },
  primary: { bg: C.primaryBg, fg: C.primaryDark },
};

export function Strip({ text, tone = 'primary', icon = 'info', title }: { text: string; tone?: Tone; icon?: IconName; title?: string }) {
  const t = SOFT_TONES[tone];
  return (
    <View style={[s.strip, { backgroundColor: t.bg }]}>
      <ZIcon name={icon} size={16} color={t.fg} />
      <View style={{ flex: 1, marginLeft: 8 }}>
        {title ? <Text style={[s.stripTitle, { color: C.tPrimary }]}>{title}</Text> : null}
        <Text style={[s.stripText, { color: title ? C.tSecondary : t.fg }]}>{text}</Text>
      </View>
    </View>
  );
}

/** A row of a card list: icon well, title, subtitle, a badge or lock line, chevron. */
export function ListRow({
  icon,
  title,
  subtitle,
  badge,
  locked,
  onPress,
  last,
  testID,
}: {
  icon?: IconName;
  title: string;
  subtitle?: string | null;
  badge?: React.ReactNode;
  locked?: string | null;
  onPress?: () => void;
  last?: boolean;
  testID?: string;
}) {
  const dim = !!locked;
  return (
    <Pressable style={[s.row, !last && s.rowDivider]} onPress={onPress} testID={testID}>
      {icon ? (
        <View style={[s.rowWell, dim && { backgroundColor: C.muted }]}>
          <ZIcon name={icon} size={20} color={dim ? C.tMuted : C.primary} />
        </View>
      ) : null}
      <View style={{ flex: 1 }}>
        <Text style={[s.rowTitle, dim && { color: C.tMuted }]}>{title}</Text>
        {subtitle ? <Text style={s.rowSub}>{subtitle}</Text> : null}
        {locked ? (
          <View style={s.lockLine}>
            <ZIcon name="lock" size={12} color={C.tMuted} />
            <Text style={s.lockText}>{locked}</Text>
          </View>
        ) : badge ? (
          <View style={{ flexDirection: 'row', marginTop: 4 }}>{badge}</View>
        ) : null}
      </View>
      <ZIcon name="chevron-right" size={18} color={C.tMuted} />
    </Pressable>
  );
}

/** The "0/500" counter under a comments box. */
export const CharCounter = ({ used, limit }: { used: number; limit: number }) => <Text style={s.counter}>{`${used}/${limit}`}</Text>;

/** Yes / No conformance choice (conformance_choice): two radio cards, green / red when selected. */
export function ConformanceChoice({
  value,
  onChange,
  options = ['Yes', 'No'],
  disabled,
  testIDPrefix = 'conf',
}: {
  value: string | null;
  onChange: (v: string) => void;
  options?: string[];
  disabled?: boolean;
  testIDPrefix?: string;
}) {
  const t = useT();
  // The options are the stored values; Yes, No and Partial show as Admin texts.
  const shown = (o: string) => (o === 'Yes' ? t('common.yes') : o === 'No' ? t('common.no') : o === 'Partial' ? t('ui.conformance.partial') : o);
  return (
    <View style={{ flexDirection: 'row', gap: 10 }}>
      {options.map(o => {
        const on = value === o;
        const tone = o === 'Yes' ? { fg: C.success, bg: C.successBg } : o === 'No' ? { fg: C.danger, bg: C.dangerBg } : { fg: C.warning, bg: C.warningBg };
        return (
          <Pressable
            key={o}
            style={[s.choice, { borderColor: on ? tone.fg : C.border, borderWidth: on ? 2 : 1, backgroundColor: on ? tone.bg : C.surface }]}
            onPress={disabled ? undefined : () => onChange(o)}
            accessibilityRole="radio"
            accessibilityState={{ selected: on, disabled }}
            testID={`${testIDPrefix}-${o.toLowerCase()}`}
          >
            <View style={[s.radio, { borderColor: on ? tone.fg : C.border }]}>{on ? <View style={[s.radioDot, { backgroundColor: tone.fg }]} /> : null}</View>
            <Text style={[s.choiceText, { color: on ? tone.fg : C.tPrimary, fontWeight: on ? '700' : '500' }]}>{shown(o)}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

/** Dashed "nothing captured yet" tile. */
export function DashedTile({ label, icon = 'camera', onPress, size = 96, testID }: { label: string; icon?: IconName; onPress?: () => void; size?: number; testID?: string }) {
  return (
    <Pressable style={[s.dashed, { width: size, height: size }]} onPress={onPress} testID={testID}>
      <ZIcon name={icon} size={22} color={C.tMuted} />
      <Text style={s.dashedText}>{label}</Text>
    </Pressable>
  );
}

/** A centred modal sheet over a dim backdrop (team popup, punch-out, add evidence). */
export function Sheet({ children, onClose, title, testID }: { children: React.ReactNode; onClose?: () => void; title?: string; testID?: string }) {
  const keyboard = useKeyboardHeight();
  const insets = useSafeAreaInsets();
  const t = useT();
  // 2026-12-04: clear of the status and navigation bars; a tall sheet stops at the screen and its list scrolls.
  return (
    <View style={[s.backdrop, { paddingTop: 20 + insets.top, paddingBottom: keyboard || 20 + insets.bottom }]} testID={testID}>
      <View style={s.sheet}>
        {title || onClose ? (
          <View style={s.sheetHead}>
            <Text style={s.sheetTitle}>{title ?? ''}</Text>
            {onClose ? (
              <Pressable onPress={onClose} hitSlop={10} testID={testID ? `${testID}-close` : undefined} accessibilityLabel={t('common.close')}>
                <ZIcon name="close" size={20} color={C.tSecondary} />
              </Pressable>
            ) : null}
          </View>
        ) : null}
        {children}
      </View>
    </View>
  );
}

export const z = StyleSheet.create({
  screenPad: { padding: 16, paddingBottom: 32 },
  h1: { fontSize: 23, fontWeight: '800', color: C.tPrimary },
  h2: { fontSize: 18, fontWeight: '700', color: C.tPrimary },
  title: { fontSize: 16, fontWeight: '700', color: C.tPrimary },
  body: { fontSize: 14, color: C.tPrimary },
  sub: { fontSize: 13, fontWeight: '500', color: C.tSecondary },
  muted: { fontSize: 12, fontWeight: '500', color: C.tMuted },
  idText: { fontSize: 12, fontWeight: '700', color: C.primaryDark, letterSpacing: 0.5 },
  rowBetween: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  rowCenter: { flexDirection: 'row', alignItems: 'center' },
});

const s = StyleSheet.create({
  page: { flex: 1, backgroundColor: C.bg },
  hero: { backgroundColor: C.primary, paddingHorizontal: 16, paddingBottom: 18, overflow: 'hidden' },
  heroRow: { flexDirection: 'row', alignItems: 'center' },
  heroTitle: { fontSize: 21, fontWeight: '800', color: C.tInverse },
  heroSub: { fontSize: 13, fontWeight: '600', color: C.heroSubText, marginTop: 2 },
  bell: { width: 40, height: 40, borderRadius: 12, backgroundColor: C.heroOverlay, alignItems: 'center', justifyContent: 'center' },
  bellDot: { position: 'absolute', top: -4, right: -4, minWidth: 16, height: 16, borderRadius: 8, backgroundColor: C.danger, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 3 },
  bellDotText: { color: C.tInverse, fontSize: 11, fontWeight: '700' },
  plain: { backgroundColor: C.primary, paddingHorizontal: 20, paddingBottom: 16, flexDirection: 'row', alignItems: 'center', overflow: 'hidden' },
  plainTitle: { fontSize: 22, fontWeight: '800', color: C.tInverse },
  plainSub: { fontSize: 12, fontWeight: '600', color: C.heroSubText, marginTop: 4 },
  mark: { backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center' },
  tabs: { flexDirection: 'row', backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingTop: 10 },
  tab: { flex: 1, alignItems: 'center' },
  tabLabel: { fontSize: 11, fontWeight: '700', marginTop: 4 },
  card: { backgroundColor: C.surface, borderRadius: 14, padding: 16, marginBottom: 12, elevation: 3, shadowColor: C.primaryDark, shadowOpacity: 0.18, shadowRadius: 8, shadowOffset: { width: 0, height: 2 } },
  submit: { minHeight: 52, borderRadius: 12, backgroundColor: C.primary, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 16 },
  submitIdle: { backgroundColor: C.muted },
  submitText: { fontSize: 15, fontWeight: '700', color: C.tInverse, letterSpacing: 0.3, textAlign: 'center' },
  button: { minHeight: 48, borderRadius: 10, borderWidth: 1, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', paddingHorizontal: 16 },
  buttonSmall: { minHeight: 40, paddingHorizontal: 12 },
  buttonDisabled: { backgroundColor: C.muted, borderColor: C.muted },
  // 2026-12-03: a label that wraps stays centred in the button.
  buttonText: { fontSize: 15, fontWeight: '700', letterSpacing: 0.3, textAlign: 'center', flexShrink: 1 },
  fieldLabel: { fontSize: 12, fontWeight: '700', color: C.tSecondary, marginBottom: 6 },
  field: { flexDirection: 'row', alignItems: 'center', borderColor: C.border, borderWidth: 1, borderRadius: 10, backgroundColor: C.surface, paddingHorizontal: 12, minHeight: 48 },
  fieldInput: { flex: 1, fontSize: 15, color: C.tPrimary, paddingVertical: 10 },
  fieldMulti: { minHeight: 96, textAlignVertical: 'top' },
  fieldTop: { alignItems: 'flex-start' },
  fieldIconTop: { marginTop: 13 },
  fieldVoice: { marginTop: 4, marginRight: -6 },
  fieldVoiceLine: { marginRight: -6 },
  fieldError: { color: C.danger, fontSize: 12, marginTop: 4 },
  badge: { borderRadius: 11, paddingHorizontal: 10, height: 22, alignItems: 'center', justifyContent: 'center', alignSelf: 'flex-start' },
  badgeSmall: { height: 18, paddingHorizontal: 8, borderRadius: 9 },
  badgeText: { fontSize: 11, fontWeight: '800', letterSpacing: 0.4 },
  chip: { height: 28, borderRadius: 14, paddingHorizontal: 14, backgroundColor: C.surface, borderWidth: 1, borderColor: C.primaryEdge, alignItems: 'center', justifyContent: 'center', marginRight: 8 },
  chipText: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 8, marginBottom: 8 },
  sectionLabel: { fontSize: 12, fontWeight: '800', color: C.primaryDark, letterSpacing: 0.5 },
  empty: { alignItems: 'center', paddingVertical: 28, paddingHorizontal: 24 },
  emptyWell: { width: 88, height: 88, borderRadius: 44, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  emptyHeadline: { fontSize: 16, fontWeight: '700', color: C.tPrimary, marginTop: 18, textAlign: 'center' },
  emptyLine: { fontSize: 12, fontWeight: '500', color: C.tMuted, marginTop: 6, textAlign: 'center' },
  strip: { flexDirection: 'row', alignItems: 'flex-start', borderRadius: 10, padding: 12, marginBottom: 12 },
  stripTitle: { fontSize: 13, fontWeight: '800' },
  stripText: { fontSize: 12, fontWeight: '500' },
  row: { flexDirection: 'row', alignItems: 'center', paddingVertical: 12 },
  rowDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  rowWell: { width: 44, height: 44, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  rowTitle: { fontSize: 15, fontWeight: '700', color: C.tPrimary },
  rowSub: { fontSize: 12, fontWeight: '500', color: C.tSecondary, marginTop: 2 },
  lockLine: { flexDirection: 'row', alignItems: 'center', marginTop: 4 },
  lockText: { fontSize: 11, color: C.tMuted, marginLeft: 4 },
  counter: { fontSize: 11, color: C.tMuted, textAlign: 'right', marginTop: 4 },
  choice: { flex: 1, minHeight: 56, borderRadius: 10, flexDirection: 'row', alignItems: 'center', paddingHorizontal: 14 },
  radio: { width: 20, height: 20, borderRadius: 10, borderWidth: 2, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  radioDot: { width: 11, height: 11, borderRadius: 6 },
  choiceText: { fontSize: 16 },
  dashed: { borderRadius: 12, borderWidth: 1.5, borderColor: C.border, borderStyle: 'dashed', backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center' },
  dashedText: { fontSize: 11, color: C.tMuted, marginTop: 6, textAlign: 'center' },
  backdrop: { position: 'absolute', top: 0, left: 0, right: 0, bottom: 0, backgroundColor: 'rgba(15,23,42,0.45)', justifyContent: 'center', padding: 20 },
  sheet: { backgroundColor: C.surface, borderRadius: 16, padding: 18, maxHeight: '100%' },
  sheetHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 12 },
  sheetTitle: { fontSize: 18, fontWeight: '800', color: C.tPrimary },
});
