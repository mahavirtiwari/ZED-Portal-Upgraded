/**
 * Codegen spec of the shared native module (Android, Kotlin: packages/shared/android).
 *
 * Everything the legacy apps did with Android APIs that React Native does not offer one to one lives here,
 * so that the behaviour (and, for photos, the pixels) stays exactly as in the legacy code: device info,
 * the fused location fetch of LocationFetcher, the camera intent and the photo pipeline of
 * PhotoCaptureHelper (scale, EXIF rotation, time/latitude/longitude stamp, JPEG qualities, file names).
 */
import type { TurboModule } from 'react-native';
import { TurboModuleRegistry } from 'react-native';

export type NativeDeviceInfo = {
  deviceId: string;
  osVersion: string;
  apiLevel: number;
  device: string;
  modelProduct: string;
  manufacturer: string;
};

export type NativeAppInfo = {
  packageName: string;
  versionName: string;
  versionCode: number;
  /** Android string resource `zed_environment` of the app (production, staging or local). */
  environment: string;
};

export type NativeMemoryInfo = {
  availableRamMb: number;
  availableStorageMb: number;
};

export type NativeLocation = {
  latitude: number;
  longitude: number;
  /** Java Double.toString of the coordinates, as the legacy code stamps and sends them. */
  latitudeText: string;
  longitudeText: string;
  accuracy: number;
  time: number;
};

/** 2026-12-30: the phone's clock (phoneClock.ts). */
export type NativeClock = {
  /** Settings.Global.AUTO_TIME. */
  autoTime: boolean;
  /** The time zone's difference from UTC now, in minutes (India 330). */
  utcOffsetMinutes: number;
  /** System.currentTimeMillis(). */
  now: number;
  /** The server's time now by the phone's running time (SystemClock.elapsedRealtime); 0 when not known since the phone was switched on. */
  serverTime: number;
};

export type NativeCaptureResult = {
  /** content:// uri handed to the camera (FileProvider). */
  uri: string;
  /** Absolute path of the temporary capture file (cacheDir/SharedDocs/Geostat_yyyyMMdd_HHmmss_*.jpg). */
  tempPath: string;
};

export type NativePickResult = {
  uri: string;
  /** Size in bytes when the provider reports it, else -1. */
  size: number;
};

export type NativeProcessedImage = {
  /** filesDir/<UUID>.<ext> written with JPEG quality 100. */
  photoPath: string;
  /** Base64 (NO_WRAP) of the stamped bitmap compressed with JPEG quality 75 (legacy getBitmapString). */
  base64: string;
  /** The "MMM dd, yyyy h:mm a" (Locale.ENGLISH) text drawn on the image, also the PhotoData timeStamp. */
  timeStamp: string;
  width: number;
  height: number;
};

export type NativeInlineImage = {
  /** Base64.DEFAULT (line breaks every 76 characters) of the stamped bitmap as JPEG quality 75. */
  base64: string;
  timeStamp: string;
  width: number;
  height: number;
};

/** 2026-12-30: a small grey copy of a photo for realPicture.ts. */
export type NativeGreyPicture = {
  width: number;
  height: number;
  /** Base64 (NO_WRAP): one byte per pixel, row by row, upright. */
  grey: string;
  /** The same of a `detailSize` square of the photo's middle at full resolution; empty (size 0) when it cannot be read. */
  detail: string;
  detailSize: number;
  /** EXIF focal length for 35 mm film; 0 when the phone does not write it. */
  focal35: number;
};

export type NativePickedTime = { text: string; hour: number; minute: number };

/** 2026-12-01 (the consultant app's Owner Video Byte): a recorded or picked video, copied into filesDir/OwnerVideos. */
export type NativeVideo = {
  path: string;
  durationMs: number;
  size: number;
  /** MediaMetadataRetriever's container type, e.g. video/mp4. */
  mimeType: string;
  /** Base64 (NO_WRAP) JPEG of a frame near the start, at most 480 px wide; empty when none could be read. */
  thumbnail: string;
};

export interface Spec extends TurboModule {
  getDeviceInfo(): NativeDeviceInfo;
  getAppInfo(): NativeAppInfo;
  getMemoryInfo(): NativeMemoryInfo;
  isAutoTimeEnabled(): boolean;
  getClock(): NativeClock;
  /** The server's time of an answer just received (milliseconds since 1970, UTC). */
  noteServerTime(serverMs: number): void;
  isGpsEnabled(): boolean;
  openLocationSettings(): void;
  /** LocationFetcher: fused provider, high accuracy, accuracy <= 100 m, fix younger than 15 min, 10 s timeout. */
  getCurrentLocation(timeoutMs: number): Promise<NativeLocation>;

  /** MediaStore.ACTION_IMAGE_CAPTURE into a temp file; resolves null when the user cancels. */
  capturePhoto(): Promise<NativeCaptureResult | null>;
  /** The same, asking for the front camera (site assessor selfie). */
  capturePhotoFront(): Promise<NativeCaptureResult | null>;
  /** Intent.ACTION_PICK on MediaStore images; resolves null when cancelled. */
  pickImage(): Promise<NativePickResult | null>;
  /** Intent.ACTION_OPEN_DOCUMENT for application/pdf; resolves null when cancelled. */
  pickPdf(): Promise<NativePickResult | null>;
  /** The legacy getScaledBitmap + copyImage + getBitmapString pipeline. Stamps only when both coordinates are given. */
  processImage(uri: string, latitude: string | null, longitude: string | null): Promise<NativeProcessedImage>;
  /**
   * The older pipeline of the site assessor / consultant apps: at most 1280 px, EXIF rotation, the same stamp, base64
   * (wrapped, Base64.DEFAULT) of JPEG 75. No file is written.
   */
  processImageInline(uri: string, latitude: string | null, longitude: string | null): Promise<NativeInlineImage>;
  /** processImageInline with another JPEG quality (the consultant app compressed at 100). */
  processImageInlineQuality(uri: string, latitude: string | null, longitude: string | null, quality: number): Promise<NativeInlineImage>;
  /** 2026-12-30: the photo in grey, at most `maxSize` px, and its middle at full resolution (realPicture.ts judges them). */
  greyPicture(uri: string, maxSize: number, detailSize: number): Promise<NativeGreyPicture>;
  /**
   * MediaStore.ACTION_VIDEO_CAPTURE into filesDir/OwnerVideos/<UUID>.mp4, the camera stopping by itself after `maxSeconds`
   * (EXTRA_DURATION_LIMIT, high quality); null when the user cancels.
   */
  captureVideo(maxSeconds: number): Promise<NativeVideo | null>;
  /** Intent.ACTION_PICK on MediaStore videos, copied into filesDir/OwnerVideos; null when cancelled. */
  pickVideo(): Promise<NativeVideo | null>;
  /** Opens a video of filesDir/OwnerVideos in the phone's player. */
  openVideo(path: string): void;
  /** Copies a picked PDF to filesDir/<UUID>.pdf and returns the path. */
  copyPdf(uri: string): Promise<string>;
  /** Reads a file as base64 (used for PDFs, which have no thumbnail). */
  readFileBase64(path: string): Promise<string>;
  deleteFile(path: string): boolean;
  fileExists(path: string): boolean;
  /** Copies to cacheDir/SharedDocs/Image.jpg and opens an image viewer (legacy viewImage). */
  openImage(path: string): void;
  /** Copies to cacheDir/SharedDocs/<fileName> and opens a PDF viewer (legacy openPdf). */
  openPdf(path: string, fileName: string): void;
  /**
   * 2026-12-04: copies a downloaded file to cacheDir/SharedDocs/<fileName> and opens it in an app for its type (a Word or
   * Excel suggested template of an NC); a toast when the phone has none.
   */
  openFile(path: string, fileName: string, mimeType: string): void;
  /**
   * 2026-12-04: plays a video full screen inside the app (ZedVideoActivity), never as a download or a link out: `kind`
   * "youtube" (`src` a youtube-nocookie.com embed address), "file" (a video file's https address, HTML5 player without a
   * download control) or "page" (another https page, kept on its own site, downloads refused).
   */
  playVideo(kind: string, src: string, title: string): void;

  /** DatePickerDialog (new: the Admin's custom date fields); `yyyy-MM-dd` in and out, null when cancelled. */
  pickDate(initial: string | null): Promise<string | null>;
  /** DatePickerDialog limited to [minMillis, maxMillis] (negative: no limit); `yyyy-MM-dd`, null when cancelled. */
  pickDateInRange(initial: string | null, minMillis: number, maxMillis: number): Promise<string | null>;
  /** TimePickerDialog (12-hour) at hour:minute (negative: now); the time in the device's format, null when cancelled. */
  pickTime(hour: number, minute: number): Promise<NativePickedTime | null>;
  /** Downloads to cacheDir/downloads/<fileName> and returns the path; sends the app sign-in token header when given. */
  downloadFile(url: string, fileName: string, appToken: string | null): Promise<string>;

  /** New (2026-11-21, voice typing in comment boxes): whether the phone has a speech recognizer (RecognizerIntent). */
  isSpeechAvailable(): boolean;
  /**
   * RecognizerIntent.ACTION_RECOGNIZE_SPEECH (free form, the phone's own speech service and its microphone dialog) in
   * `language` (a BCP 47 tag such as en-IN or hi-IN) with `prompt` shown in the dialog; the best match, null when the
   * user cancelled or nothing was heard.
   */
  recognizeSpeech(language: string, prompt: string | null): Promise<string | null>;

  setClipboard(text: string): void;
  /** PBKDF2-HMAC-SHA256, hex encoded. */
  hashPassword(password: string, saltHex: string, iterations: number): string;
  randomHex(bytes: number): string;

  /**
   * SharedPreferences of the legacy app (same file names and keys). New in V4: string values are written encrypted
   * with the Android Keystore key (`zedenc1:` + AES-GCM); plain legacy values are still read.
   */
  getPreference(file: string, key: string): string | null;
  setPreference(file: string, key: string, value: string): void;
  /** SharedPreferences.putBoolean (legacy flags such as SiteTourStatus and the site tour instructions). */
  setPreferenceBoolean(file: string, key: string, value: boolean): void;
  removePreference(file: string, key: string): void;
  /** Rewrites the plain string values of a preference file encrypted (legacy values; idempotent). */
  protectPreferences(file: string): void;

  // ---- Encrypted databases (db/encryptedDatabase.ts) ----

  /** The install's database key (64 hex), random, kept wrapped by an Android Keystore key; made on first use. */
  getDatabaseKey(): string;
  /** databases/<name>: 'missing', 'plain' (SQLite header, or an empty file with a journal) or 'encrypted'. */
  getDatabaseFileState(name: string): string;
  /** context.getDatabasePath(name). */
  getDatabasePath(name: string): string;
  /** Deletes a temporary copy (`*.zedenc-tmp` only) with its journal files. */
  deleteTempDatabase(name: string): void;
  /**
   * Replaces databases/<name> by the verified encrypted copy (atomic rename). Refuses (throws) while the plain file
   * still has a non-empty -wal or -journal; removes its -shm and empty -wal first.
   */
  replaceDatabaseWithEncrypted(name: string, tempName: string): void;
  /** Renames databases/<name> and its journal files to `<name>.<reason>-<millis>` (never deletes); returns the new name. */
  moveDatabaseAside(name: string, reason: string): string;
}

export default TurboModuleRegistry.get<Spec>('ZedDevice');
