import React, { useEffect, useRef, useState } from 'react';
import { BackHandler, Image, PermissionsAndroid, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import Svg, { Defs, RadialGradient, Rect, Stop } from 'react-native-svg';
import {
  BrandLogo,
  colors,
  dimens,
  errorOf,
  HtmlText,
  Icon,
  isNetworkAvailable,
  isNetworkError,
  isSuccess,
  OutlinedInput,
  plainId,
  ScreenFrame,
  SESSION_EXPIRED_PARAM,
  textStyles,
  UNKNOWN_ERROR,
  useNavigation,
  useAppText,
  useBrandTheme,
  useRoute,
  useUi,
  ZedButton,
  zedDevice,
} from '@zed/shared';
import { icons } from '../assets/icons';
import { images } from '../assets/images';
import { useMsme } from '../app/context';
import { updateCertificationDetails, type LoginResponse } from '../models';
import { queueOutstanding, syncNow } from '../sync/queue';
import { GearDivider } from '../ui/legacy';
import { PasswordToggle } from './PasswordScreens';

const SPLASH_MS = 2500;
const NETWORK_UNAVAILABLE = 'Network Unavailable';
const LOW_RAM =
  'The memory available on your device seems to be less, this may affect the functionality of this application.\n\nPlease try closing all the background applications to free the memory and try again';
const LOW_STORAGE =
  'The memory available on your device seems to be less, this may affect the functionality of this application.\n\nPlease try uninstalling unnecessary apps or removing unused files to free the memory and try again';
const PERMISSIONS_NEEDED = 'The app needs some permissions to function properly. Please grant all the permissions to proceed.';
const PERMISSIONS_DENIED =
  'You have denied the permissions required for proper functioning of the app. Please go to the settings and provide all the permissions then relaunch the app to proceed.';

const PERMISSIONS = [
  { name: PermissionsAndroid.PERMISSIONS.ACCESS_FINE_LOCATION, rationale: 'Location permission needed to access current location' },
  { name: PermissionsAndroid.PERMISSIONS.CAMERA, rationale: 'Camera permission needed to capture images' },
];

/** LauncherActivity + SplashFragment + LoginFragment. */
export function LauncherScreen() {
  const app = useMsme();
  const ui = useUi();
  const nav = useNavigation();
  // New (audit C1): opened by the server's end of the sign-in, with its text; the login shows at once.
  const expired = useRoute<{ [SESSION_EXPIRED_PARAM]?: string }>().params[SESSION_EXPIRED_PARAM];
  const [showLogin, setShowLogin] = useState(!!expired);

  useEffect(() => {
    app.resetUser();
    if (expired) {
      ui.alert(null, expired, [{ text: 'OK' }], false);
      return;
    }
    const t = setTimeout(() => setShowLogin(true), SPLASH_MS);
    startupChecks(ui);
    return () => clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <ScreenFrame title="ZED MSME" showHeader={false}>
      {showLogin ? <LoginForm onSuccess={() => onLoginSuccess(app, ui, nav)} /> : <Splash />}
    </ScreenFrame>
  );
}

function onLoginSuccess(app: ReturnType<typeof useMsme>, ui: ReturnType<typeof useUi>, nav: ReturnType<typeof useNavigation>) {
  // startActivity(DashboardActivity.getIntent(this, true)); showToast("Login Success"); finish()
  nav.reset([{ name: 'Dashboard', params: { fromLogin: true } }]);
  ui.toast('Login Success', { long: true });
  // New: anything left unsent (by this app or the legacy one) is queued and sent when possible.
  queueOutstanding(app)
    .then(() => syncNow(app))
    .catch(() => undefined);
}

function Splash() {
  return (
    <View style={styles.splash}>
      <Image source={images.main_logo} style={styles.splashLogo} resizeMode="contain" />
      {/* 2026-11-15: the Admin's logo (Admin → Settings → Branding) in place of the ZED logo, which stays the fallback. */}
      <BrandLogo fallback={images.zed_banner} style={styles.banner} testID="splash-logo" />
    </View>
  );
}

/** checkAvailableRAM, checkAvailableMemory, then the permissions. */
function startupChecks(ui: ReturnType<typeof useUi>) {
  const exit = [{ text: 'Exit', onPress: () => BackHandler.exitApp() }];
  try {
    const mem = zedDevice().getMemoryInfo();
    if (mem.availableRamMb < 128) return ui.alert(null, LOW_RAM, exit, false);
    if (mem.availableStorageMb < 128) return ui.alert(null, LOW_STORAGE, exit, false);
  } catch {
    // not fatal
  }
  checkPermissions(ui);
}

async function checkPermissions(ui: ReturnType<typeof useUi>) {
  const missing = [];
  for (const p of PERMISSIONS) if (!(await PermissionsAndroid.check(p.name))) missing.push(p);
  if (missing.length === 0) return;
  const askAll = async () => {
    for (const p of PERMISSIONS) {
      if (await PermissionsAndroid.check(p.name)) continue;
      const r = await PermissionsAndroid.request(p.name, { title: '', message: p.rationale, buttonPositive: 'OK' });
      if (r === PermissionsAndroid.RESULTS.NEVER_ASK_AGAIN) {
        ui.alert(null, PERMISSIONS_DENIED, [{ text: 'OK', onPress: () => BackHandler.exitApp() }], false);
        return;
      }
      if (r !== PermissionsAndroid.RESULTS.GRANTED) {
        ui.toast('Permission not granted', { long: true });
        ui.alert(null, PERMISSIONS_NEEDED, [{ text: 'OK', onPress: askAll }], false);
        return;
      }
    }
    ui.toast('All the permissions granted, please proceed with login.', { long: true });
  };
  ui.alert(null, PERMISSIONS_NEEDED, [{ text: 'OK', onPress: askAll }], false);
}

/** LoginFragment as the applicant app shows it: ZED ID and password, FORGOT PASSWORD? and the New User box. */
function LoginForm({ onSuccess }: { onSuccess: () => void }) {
  const app = useMsme();
  const ui = useUi();
  const nav = useNavigation();
  const newUser = useAppText('app.msme.login.newUserEligibility');
  const theme = useBrandTheme();
  const [zedId, setZedId] = useState('');
  const [password, setPassword] = useState('');
  const [errors, setErrors] = useState<{ zedId?: string; password?: string }>({});
  const [showPassword, setShowPassword] = useState(false);
  const busy = useRef(false);

  const login = async () => {
    // A blank field shows its error marker and stops (in this order). The ZED ID is read upper-cased; the password as
    // typed (the portal's password is case-sensitive; the Bronze surveillance build upper-cased it).
    const username = plainId(zedId).trim().toUpperCase();
    if (username === '') return setErrors({ zedId: '' });
    if (password.trim() === '') return setErrors({ password: '' });
    const pwd = password;
    setErrors({});
    if (busy.current) return;
    busy.current = true;
    try {
      if (await isNetworkAvailable()) {
        ui.showLoading();
        let response: LoginResponse;
        try {
          response = await app.api.login(username, pwd);
        } catch (e) {
          response = { status: '0', errorMessage: e instanceof Error ? e.message : UNKNOWN_ERROR, remoteAssessmentData: { isSelfieSubmitted: false } };
          if (isNetworkError(e) && (await app.offlineLogin(username, pwd))) {
            // The server could not be reached although a network is connected: fall back to the offline login.
            ui.hideLoading();
            return onSuccess();
          }
        } finally {
          ui.hideLoading();
        }
        if (isSuccess(response)) {
          await app.onlineLoginSucceeded(username, pwd, response, (local, server) => {
            const serverStatus = server.MsmeDetails?.msmeStatus;
            const localStatus = local.MsmeDetails?.msmeStatus;
            if (serverStatus && localStatus) updateCertificationDetails(localStatus, serverStatus);
          });
          // New: the Admin texts and the Basic Information form are refreshed after login (not awaited).
          app.refreshServerContent().catch(() => undefined);
          onSuccess();
        } else {
          ui.snackbar(errorOf(response));
        }
      } else if (await app.offlineLogin(username, pwd)) {
        onSuccess();
      } else {
        ui.toast(NETWORK_UNAVAILABLE, { long: true });
      }
    } finally {
      busy.current = false;
    }
  };

  return (
    <ScrollView contentContainerStyle={styles.login} keyboardShouldPersistTaps="handled">
      <Image source={images.main_logo} style={styles.loginLogo} resizeMode="contain" />
      <BrandLogo fallback={images.zed_banner} style={[styles.banner, { marginBottom: dimens.padding2 }]} testID="login-logo" />
      <Text style={[textStyles.defaultLabel, styles.label]}>ZED ID</Text>
      <View style={styles.input}>
        <OutlinedInput value={zedId} onChangeText={t => (setZedId(t), setErrors({}))} error={errors.zedId} autoCapitalize="characters" idText testID="login-zed-id" />
      </View>
      <Text style={[textStyles.defaultLabel, styles.label]}>Password</Text>
      <View style={styles.input}>
        <OutlinedInput
          value={password}
          onChangeText={t => (setPassword(t), setErrors({}))}
          error={errors.password}
          secureTextEntry={!showPassword}
          autoCapitalize="none"
          testID="login-password"
          right={<PasswordToggle shown={showPassword} onToggle={() => setShowPassword(s => !s)} testID="password-toggle" />}
        />
      </View>
      <View style={styles.loginRow}>
        <Pressable
          style={({ pressed }) => [styles.forgot, theme && { borderColor: theme.mid }, pressed && styles.forgotPressed]}
          onPress={() => nav.push('ForgotPassword')}
          accessibilityRole="button"
          testID="forgot-password">
          <Icon icon={icons.ic_key_teal} size={18} />
          {/* 2026-11-14: kept inside its border on narrow phones and large font sizes (it shrinks, never overflows). */}
          <Text style={[styles.forgotText, theme && { color: theme.dark }]} numberOfLines={1} adjustsFontSizeToFit minimumFontScale={0.6}>
            FORGOT PASSWORD?
          </Text>
        </Pressable>
        <ZedButton title="Login" onPress={login} style={{ flex: 1 }} testID="login-button" />
      </View>
      <GearDivider style={styles.divider} />
      <View style={[styles.newUser, theme && { backgroundColor: theme.mid }]} testID="new-user">
        <RegisterOptionBackground />
        <Text style={styles.newUserTitle}>New User</Text>
        {newUser ? <HtmlText html={newUser.html} style={styles.newUserText} /> : null}
        <ZedButton
          title="Register Now"
          onPress={() => nav.push('Registration')}
          style={styles.registerButton}
          textStyle={{ color: colors.black }}
          testID="register-now"
        />
      </View>
    </ScrollView>
  );
}

/**
 * drawable/register_option_background: a radial gradient from the secondary colour (80% across, 10% down) to the app
 * colour at 320 dp, in rounded corners (8 dp).
 */
function RegisterOptionBackground() {
  const [size, setSize] = useState<{ w: number; h: number } | null>(null);
  // 2026-11-15: in the Admin's theme, accent to mid (today: the secondary colour to the app colour).
  const theme = useBrandTheme();
  return (
    <View
      pointerEvents="none"
      style={[StyleSheet.absoluteFill, styles.newUserBackground]}
      onLayout={e => setSize({ w: e.nativeEvent.layout.width, h: e.nativeEvent.layout.height })}>
      {size ? (
        <Svg width={size.w} height={size.h}>
          <Defs>
            <RadialGradient id="register" gradientUnits="userSpaceOnUse" cx={size.w * 0.8} cy={size.h * 0.1} r={320}>
              <Stop offset="0" stopColor={theme?.accent ?? colors.appColorSecondary} />
              <Stop offset="1" stopColor={theme?.mid ?? colors.appColor} />
            </RadialGradient>
          </Defs>
          <Rect x="0" y="0" width={size.w} height={size.h} rx={dimens.padding2} ry={dimens.padding2} fill="url(#register)" />
        </Svg>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  splash: { flex: 1, alignItems: 'center', justifyContent: 'center', padding: dimens.padding4 },
  splashLogo: { width: '100%', height: 320, margin: dimens.padding2 },
  banner: { height: 72, width: 300, margin: dimens.padding2 },
  login: { alignItems: 'center', padding: dimens.padding3, backgroundColor: colors.white },
  loginLogo: { height: 280, width: '100%' },
  label: { alignSelf: 'stretch' },
  input: { alignSelf: 'stretch', marginHorizontal: dimens.padding1 },
  loginRow: { flexDirection: 'row', alignItems: 'center', alignSelf: 'stretch' },
  // Highlighted (2026-11-07): an outlined teal button with a key icon beside the solid LOGIN button.
  forgot: {
    flex: 1,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    borderWidth: 1.5,
    borderColor: colors.appColor,
    borderRadius: 5,
    paddingVertical: dimens.padding2,
    paddingHorizontal: dimens.padding2,
    marginRight: dimens.padding2,
    minHeight: 48,
    overflow: 'hidden',
  },
  forgotPressed: { backgroundColor: colors.appColor3 },
  forgotText: { flexShrink: 1, color: colors.appColorDark, fontSize: 13, fontWeight: 'bold', marginLeft: 6 },
  divider: { alignSelf: 'stretch', marginHorizontal: dimens.padding1 },
  newUser: { alignSelf: 'stretch', padding: dimens.padding3, borderRadius: dimens.padding2, overflow: 'hidden', backgroundColor: colors.appColor },
  newUserBackground: { borderRadius: dimens.padding2, overflow: 'hidden' },
  newUserTitle: { color: colors.white, fontSize: 24, fontWeight: 'bold' },
  newUserText: { color: colors.white },
  registerButton: { alignSelf: 'stretch', backgroundColor: colors.white, marginTop: dimens.padding3 },
});
