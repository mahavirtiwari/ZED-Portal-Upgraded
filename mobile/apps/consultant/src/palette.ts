// Imported first by index.js (before any @zed/shared module loads): the legacy app's colours (res/values/colors.xml,
// Theme.Styled) for the shared components. Material accents, buttons and dialogs use `primary` there.
(globalThis as { __ZED_PALETTE__?: Record<string, string> }).__ZED_PALETTE__ = {
  appColor: '#45A5AD',
  appColorDark: '#23686E',
  appColor3: '#45A5AD33', // React Native reads #RRGGBBAA (Android's #AARRGGBB)
  appColor90: '#45A5ADE6',
  appColorSecondary: '#45A5AD',
  textColor: '#141617',
  darkGrey: '#141617',
  labelColor: '#454545',
};

export {};
