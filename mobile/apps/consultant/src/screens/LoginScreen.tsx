import React, { useEffect, useRef, useState } from 'react';
import { BackHandler, Image, Linking, PermissionsAndroid, Pressable, StyleSheet, Text, View } from 'react-native';
import { BrandLogo, isNetworkAvailable, SESSION_EXPIRED_PARAM, useBackHandler, useBrandTheme, useNavigation, useRoute, useUi, zedDevice } from '@zed/shared';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { images as legacyImages } from '../assets/images';
import { normalizeSignIn, signIn } from '../flows/login';
import { C, Card, Field, HeroHeader, images, Strip, SubmitButton, useKeyboardHeight, z, ZIcon, ZScroll } from '../ui/zed';
import { showUpdateAlert } from './assessmentActions';

/** Storage is not asked from Android 13 on (as the legacy isTiramisuOrMore). */
const permissions = (t: T) => [
  { name: PermissionsAndroid.PERMISSIONS.ACCESS_FINE_LOCATION, rationale: t('login.permission.location') },
  { name: PermissionsAndroid.PERMISSIONS.CAMERA, rationale: t('login.permission.camera') },
];

/** checkAvailableRAM (256 MB) and checkAvailableMemory (128 MB), then the permissions. */
function startupChecks(ui: ReturnType<typeof useUi>, t: T) {
  const exit = [{ text: t('login.exit'), onPress: () => BackHandler.exitApp() }];
  try {
    const mem = zedDevice().getMemoryInfo();
    if (mem.availableRamMb < 256) return ui.alert(null, t('login.lowRam'), exit, false);
    if (mem.availableStorageMb < 128) return ui.alert(null, t('login.lowStorage'), exit, false);
  } catch {
    // not fatal
  }
  checkPermissions(ui, t);
}

async function checkPermissions(ui: ReturnType<typeof useUi>, t: T) {
  const PERMISSIONS = permissions(t);
  const missing = [];
  for (const p of PERMISSIONS) if (!(await PermissionsAndroid.check(p.name))) missing.push(p);
  if (missing.length === 0) return;
  const askAll = async () => {
    for (const p of PERMISSIONS) {
      if (await PermissionsAndroid.check(p.name)) continue;
      const r = await PermissionsAndroid.request(p.name, { title: '', message: p.rationale, buttonPositive: t('common.ok') });
      if (r === PermissionsAndroid.RESULTS.NEVER_ASK_AGAIN) {
        ui.alert(null, t('login.permissionsDenied'), [{ text: t('common.ok'), onPress: () => BackHandler.exitApp() }], false);
        return;
      }
      if (r !== PermissionsAndroid.RESULTS.GRANTED) {
        ui.toast(t('login.permissionNotGranted'));
        ui.alert(null, t('login.permissionsNeeded'), [{ text: t('common.ok'), onPress: askAll }], false);
        return;
      }
    }
    ui.toast(t('login.permissionsGranted'));
  };
  ui.alert(null, t('login.permissionsNeeded'), [{ text: t('common.ok'), onPress: askAll }], false);
}

// ------------------------------------------------------------------ 01 Splash

const SPLASH_MS = 1200;

/** New (redesign): the launcher; the sign-in page after a moment. */
export function SplashScreen() {
  const app = useSa();
  const nav = useNavigation();
  const insets = useSafeAreaInsets();
  const t = useT();
  const [cached, setCached] = useState<number | null>(null);

  useEffect(() => {
    let alive = true;
    app.store
      .count()
      .then(n => alive && setCached(n))
      .catch(() => alive && setCached(0));
    const timer = setTimeout(() => nav.reset([{ name: 'Login' }]), SPLASH_MS);
    return () => {
      alive = false;
      clearTimeout(timer);
    };
  }, [app, nav]);

  return (
    <View style={[st.splash, { paddingTop: insets.top, paddingBottom: insets.bottom + 24 }]} testID="splash">
      <View style={st.splashMain}>
        {/* 2026-11-15: the Admin's logo (Admin → Settings → Branding) in place of the ZED logo, which stays the fallback. */}
        <BrandLogo fallback={images.zedLogo} style={st.splashLogo} testID="splash-logo" />
        <Text style={st.splashTitle}>{t('splash.title')}</Text>
        <Text style={st.splashSub}>{t('splash.subtitle')}</Text>
        <View style={st.cachedChip}>
          {cached ? <ZIcon name="check" size={14} color={C.success} /> : null}
          <Text style={[st.cachedText, !cached && { color: C.tSecondary }]} testID="splash-cached">
            {cached == null ? t('splash.settingUp') : cached ? t(cached === 1 ? 'splash.cached.one' : 'splash.cached.other', { Count: cached }) : t('splash.settingUp')}
          </Text>
        </View>
      </View>
      <Text style={st.footerTitle}>{t('splash.footerTitle')}</Text>
      <Text style={st.footerText}>{t('splash.footerText')}</Text>
      <Text style={[st.footerText, { marginTop: 8 }]}>{t('splash.version', { Version: zedDevice().getAppInfo().versionName })}</Text>
    </View>
  );
}

// ------------------------------------------------------------------ 02 Sign in

/**
 * LoginActivity, redesigned: consultant ID and password (the case is picked on the dashboard). The startup checks, the
 * end of a sign-in by the server and the update question stay as they were.
 */
export function LoginScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ saDateDue?: boolean; [SESSION_EXPIRED_PARAM]?: string }>();
  const insets = useSafeAreaInsets();
  const keyboard = useKeyboardHeight();
  const theme = useBrandTheme();
  const t = useT();
  // The legacy layout pre-filled the ID prefix.
  const [assessorId, setAssessorId] = useState('ZEDCC');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const busy = useRef(false);

  useEffect(() => {
    // New (audit C1): the login page no longer sends the sign-in token; opened by the server's end of the sign-in,
    // it also closes the open assessment (its offline work stays stored) and shows the server's text.
    const expired = params[SESSION_EXPIRED_PARAM];
    if (expired) {
      app.signOut();
      ui.alert(null, expired, [{ text: t('common.ok') }], false);
      return;
    }
    // Redesign: the steps that ended at the login (end of the assessment, allocation submitted) go back to the
    // dashboard while the consultant is signed in.
    if (app.assessor) {
      app.closeAssessment();
      nav.reset([{ name: 'Home', params: { saDateDue: params.saDateDue } }]);
      return;
    }
    app.session.clear();
    startupChecks(ui, t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    const windowNote = t('login.windowNote');
    if (params.saDateDue && windowNote && !app.assessor) ui.alert(null, windowNote, [{ text: t('common.ok') }], false);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [params.saDateDue]);

  const onLogin = async () => {
    if (busy.current) return;
    const input = normalizeSignIn(assessorId, password);
    if (!input) return ui.toast(t('login.enterIdAndPassword'), { long: true });
    busy.current = true;
    try {
      const online = await isNetworkAvailable();
      if (online) ui.showLoading(t('login.pleaseWait'));
      let out;
      try {
        out = await signIn(app, input, online);
      } finally {
        if (online) ui.hideLoading();
      }
      switch (out.kind) {
        case 'proceed':
          if (out.toast) ui.toast(out.toast, { long: true });
          nav.reset([{ name: 'Home' }]);
          if (online) app.refreshServerContent().catch(() => undefined);
          break;
        case 'update':
          showUpdateAlert(ui, t);
          break;
        case 'toast':
          ui.toast(out.message, { long: true });
          break;
      }
    } finally {
      busy.current = false;
    }
  };

  return (
    <View style={{ flex: 1, backgroundColor: C.bg, paddingBottom: keyboard }}>
      {/* 2026-12-04: the last strip scrolls clear of the phone's navigation bar. */}
      <ZScroll style={{ backgroundColor: C.bg }} contentContainerStyle={[st.login, { paddingTop: 12 + insets.top, paddingBottom: 40 + (keyboard ? 0 : insets.bottom) }]} keyboardShouldPersistTaps="handled" testID="login">
        {/* The legacy sign-in page's illustration stays at the top of the page. */}
        <Image source={legacyImages.login_image} style={st.loginImage} resizeMode="contain" testID="login-image" />
        <BrandLogo fallback={images.zedMark} style={st.loginMark} testID="login-logo" />
        <Text style={[st.brand, theme && { color: theme.dark }]}>{t('login.brand')}</Text>
        <Text style={[z.h1, { textAlign: 'center', marginTop: 10 }]}>{t('login.title')}</Text>
        <Text style={[z.sub, { textAlign: 'center', marginTop: 6, marginBottom: 20 }]}>{t('login.subtitle')}</Text>
        <Card style={{ padding: 16, paddingBottom: 24 }}>
          <Field label={t('login.id')} icon="shield" value={assessorId} onChangeText={setAssessorId} autoCapitalize="characters" autoCorrect={false} testID="login-assessor-id" />
          <Field
            label={t('login.password')}
            icon="lock"
            value={password}
            onChangeText={setPassword}
            secureTextEntry={!showPassword}
            autoCapitalize="none"
            autoCorrect={false}
            testID="login-password"
            right={
              <Text onPress={() => setShowPassword(v => !v)} style={[st.show, theme && { color: theme.dark }]} testID="login-password-toggle">
                {showPassword ? t('login.hidePassword') : t('login.showPassword')}
              </Text>
            }
          />
          <Pressable style={{ alignSelf: 'flex-end', marginBottom: 14 }} onPress={() => nav.push('ForgotPassword')} testID="login-forgot">
            <Text style={[st.link, theme && { color: theme.mid }]}>{t('login.forgot')}</Text>
          </Pressable>
          <SubmitButton title={t('login.signIn')} ready onPress={onLogin} testID="login-button" />
        </Card>
        <Strip tone="primary" icon="mail" title={t('login.firstTime.title')} text={t('login.firstTime.text')} />
      </ZScroll>
    </View>
  );
}

// ------------------------------------------------------------------ 03 Forgot password

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** New (redesign): the staff password reset mail of the web, asked from the app. */
export function ForgotPasswordScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const [email, setEmail] = useState('');
  const [sent, setSent] = useState<string | null>(null);
  const keyboard = useKeyboardHeight();
  const insets = useSafeAreaInsets();
  const busy = useRef(false);

  useBackHandler(() => {
    nav.pop();
    return true;
  });

  const send = async () => {
    if (busy.current) return;
    const value = email.trim();
    if (!value || (value.includes('@') && !EMAIL.test(value))) return ui.toast(t('forgot.enterIdOrEmail'));
    if (!(await isNetworkAvailable())) return ui.toast(t('forgot.networkUnavailable'), { long: true });
    busy.current = true;
    ui.showLoading(t('forgot.pleaseWait'));
    try {
      const r = await app.forgotPassword(value.includes('@') ? { email: value } : { assessorId: value.toUpperCase() });
      if (r && String(r.status ?? '') === '1') setSent(r.errorMessage?.trim() ? r.errorMessage : t('forgot.resetLinkSent'));
      else ui.toast(r?.errorMessage?.trim() ? r.errorMessage : t('forgot.sendFailed'), { long: true });
    } catch {
      ui.toast(t('forgot.sendFailed'), { long: true });
    } finally {
      ui.hideLoading();
      busy.current = false;
    }
  };

  return (
    <View style={{ flex: 1, backgroundColor: C.bg, paddingBottom: keyboard }} testID="forgot-password">
      <HeroHeader title={t('forgot.title')} onBack={() => nav.pop()} />
      {/* 2026-12-04: the help strip scrolls clear of the phone's navigation bar. */}
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + (keyboard ? 0 : insets.bottom) }]} keyboardShouldPersistTaps="handled">
        <Text style={z.h2}>{t('forgot.heading')}</Text>
        <Text style={[z.sub, { marginTop: 6, marginBottom: 20 }]}>{t('forgot.intro')}</Text>
        <Field
          label={t('forgot.idOrEmail')}
          icon="mail"
          value={email}
          onChangeText={v => {
            setEmail(v);
            setSent(null);
          }}
          keyboardType="email-address"
          autoCapitalize="none"
          autoCorrect={false}
          testID="forgot-email"
        />
        <SubmitButton title={t('forgot.send')} ready onPress={send} style={{ marginTop: 8, marginBottom: 12 }} testID="forgot-send" />
        {sent ? <Strip tone="success" icon="check" text={sent} /> : null}
        <View style={{ height: 12 }} />
        <Pressable onPress={() => Linking.openURL('mailto:support@qcin.org').catch(() => undefined)}>
          <Strip tone="neutral" icon="help" title={t('forgot.help.title')} text={t('forgot.help.text')} />
        </Pressable>
      </ZScroll>
    </View>
  );
}

const st = StyleSheet.create({
  splash: { flex: 1, backgroundColor: '#FDF6EC', alignItems: 'center' },
  splashMain: { flex: 1, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 24 },
  // The app's own "Zed Consultancy" mark (its launcher icon), drawn smaller than the assessor's logo as it is a small image.
  splashLogo: { width: 200, height: 200 },
  splashTitle: { fontSize: 17, fontWeight: '700', color: C.tSecondary, marginTop: 28, letterSpacing: 0.5 },
  splashSub: { fontSize: 13, color: C.tMuted, marginTop: 6 },
  cachedChip: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: C.successBg, borderRadius: 16, paddingHorizontal: 14, paddingVertical: 7, marginTop: 28 },
  cachedText: { fontSize: 13, fontWeight: '700', color: C.success },
  footerTitle: { fontSize: 13, fontWeight: '700', color: C.tSecondary },
  footerText: { fontSize: 11, color: C.tMuted, marginTop: 4 },
  login: { paddingHorizontal: 20, paddingBottom: 40 },
  loginImage: { width: '100%', height: 190, alignSelf: 'center' },
  loginMark: { width: 72, height: 72, alignSelf: 'center', marginTop: 4 },
  brand: { fontSize: 22, fontWeight: '700', color: C.primaryDark, textAlign: 'center', marginTop: 10, letterSpacing: 0.5 },
  show: { color: C.primaryDark, fontWeight: '600', paddingLeft: 8 },
  link: { color: C.primary, fontWeight: '700', fontSize: 13 },
});
