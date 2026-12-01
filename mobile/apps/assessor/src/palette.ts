// Imported first by index.js (before any @zed/shared module loads): the legacy app's colours (res/values/colors.xml,
// Theme.Styled) for the shared components. Material accents, buttons and dialogs use `primary` there.
(globalThis as { __ZED_PALETTE__?: Record<string, string> }).__ZED_PALETTE__ = {
  appColor: '#FFB243',
  appColorDark: '#C97A12',
  appColor3: '#FFB24333', // React Native reads #RRGGBBAA (Android's #AARRGGBB)
  appColor90: '#FFB243E6',
  appColorSecondary: '#FFB243',
  textColor: '#141617',
  darkGrey: '#141617',
  labelColor: '#454545',
};

export {};
