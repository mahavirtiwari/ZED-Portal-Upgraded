// @zed/shared: foundation of the ZED React Native apps.

// Configuration, device, API
export * from './config/environments';
export * from './api/http';
export * from './api/legacy';
export * from './device/deviceInfo';
export { zedDevice, setZedDeviceForTesting } from './native';
export type * from './native';

// Local store and offline sync
export * from './db/types';
export * from './db/legacyLoginStore';
export * from './db/photoStore';
export * from './db/keyValueStore';
export { openDatabase } from './db/opSqlite';
export * from './db/encryptedDatabase';
export * from './sync/syncQueue';
export * from './sync/connectivity';

// Auth
export * from './auth/passwords';
export * from './auth/appSession';
export * from './auth/SessionExpiryGate';

// Photos and location
export * from './photo/photoData';
export * from './photo/evidenceName';
export * from './photo/photoCapture';
export * from './photo/usePhotoCapture';
export { bytesOf, decide, greyFromNative, judgeReal, measure, REAL_LIMITS, RealTries, UNSURE_TRIES, type GreyPicture, type RealVerdict, type RealWhy } from './photo/realPicture';
export * from './photo/realCapture';
export * from './location/location';
export * from './device/phoneClock';

// Admin texts and forms (new in V4)
export * from './content/appTexts';
export * from './content/AppTextsContext';
// Admin branding of each app: logo and colour theme (2026-11-15)
export * from './branding/appBranding';
export * from './branding/AppBrandingContext';
export * from './forms/appForms';
export * from './forms/basicInfoForm';
export * from './forms/basicInfoPoints';
export * from './forms/productDetails';

// Forms, UI, navigation
export * from './forms/validation';
export * from './forms/noEmoji';
export * from './forms/plainIds';
export * from './util/dates';
export * from './ui/theme';
export * from './ui/UiHost';
export * from './ui/components/Icon';
export * from './ui/components/Form';
export * from './ui/components/ZedTextInput';
export * from './ui/components/VoiceInput';
export * from './speech/dictation';
export * from './speech/hindiRoman';
export * from './ui/components/PhotosField';
export * from './ui/components/ProductList';
export * from './ui/components/HtmlText';
export * from './ui/components/CustomFormField';
export * from './ui/components/RowsFormField';
export * from './ui/components/ScreenFrame';
export * from './ui/components/AppStart';
export { sharedIcons } from './ui/sharedIcons';
export * from './navigation/stack';
