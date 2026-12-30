import { pbkdf2Sync, randomBytes } from 'crypto';
import { ENVIRONMENTS, HttpClient, NetworkError, setZedDeviceForTesting, type SqlDb } from '@zed/shared';
import { SaApi } from '../../src/api';
import { SaApp } from '../../src/app/SaApp';
import { memoryPrefs } from '../../src/db/stores';
import { registerHandlers } from '../../src/sync/queue';
import { memoryDb } from './sqljs';

export const DEVICE = {
  deviceId: 'test-device-1',
  osVersion: '6.6.0 (12345)',
  apiLevel: 35,
  device: 'emu64x',
  modelProduct: 'sdk_gphone64 (sdk_gphone64_x86_64)',
  manufacturer: 'Google',
};

/** The parts of a request as the server sees them (JSON body or multipart fields). */
export type SentRequest = {
  url: string;
  method: string;
  json?: Record<string, unknown>;
  fields?: Record<string, string>;
  files?: Array<{ name: string; uri: string; fileName: string; type: string }>;
  headers?: Record<string, string>;
};

type Responder = (req: SentRequest) => unknown | Promise<unknown>;

/** 2026-12-04: a responder's answer with another HTTP status (a 5xx, a gateway timeout...). */
export class HttpAnswer {
  constructor(
    readonly status: number,
    readonly body: unknown = '',
  ) {}
}

/** A fake V4 server: records requests, answers with the responder (or throws NetworkError when offline). */
export class FakeServer {
  readonly requests: SentRequest[] = [];
  online = true;
  constructor(public responder: Responder = () => ({ status: '1' })) {}

  fetch = async (url: string, init?: RequestInit): Promise<Response> => {
    if (!this.online) throw new TypeError('Network request failed');
    const req: SentRequest = { url, method: init?.method ?? 'GET', headers: { ...((init?.headers as Record<string, string>) ?? {}) } };
    const body = init?.body as unknown;
    if (typeof body === 'string') req.json = JSON.parse(body);
    else if (body && typeof body === 'object') {
      req.fields = {};
      req.files = [];
      // React Native's FormData (installed by helpers/setup.ts) exposes its parts.
      const parts = (body as { getParts: () => Array<{ fieldName: string; string?: string; uri?: string; name?: string; type?: string }> })
        .getParts()
        .map(p => [p.fieldName, p.uri ? { uri: p.uri, name: p.name, type: p.type } : p.string] as [string, unknown]);
      for (const [k, v] of parts) {
        if (v && typeof v === 'object' && 'uri' in (v as object)) {
          const f = v as { uri: string; name: string; type: string };
          req.files.push({ name: k, uri: f.uri, fileName: f.name, type: f.type });
        } else req.fields[k] = String(v);
      }
    }
    this.requests.push(req);
    const answer = await this.responder(req);
    if (answer instanceof NetworkError) throw new TypeError('Network request failed');
    if (answer instanceof HttpAnswer) {
      const body = typeof answer.body === 'string' ? answer.body : JSON.stringify(answer.body);
      return { ok: answer.status >= 200 && answer.status < 300, status: answer.status, statusText: '', text: async () => body } as Response;
    }
    const text = JSON.stringify(answer);
    return { ok: true, status: 200, statusText: 'OK', text: async () => text } as Response;
  };

  last(path: string): SentRequest | undefined {
    return [...this.requests].reverse().find(r => r.url.endsWith(path));
  }
}

export const deletedFiles: string[] = [];

export function installFakeDevice() {
  setZedDeviceForTesting({
    getDeviceInfo: () => DEVICE,
    getAppInfo: () => ({ packageName: 'com.qci.zed.consultancy', versionName: '1.3', versionCode: 75, environment: 'local' }),
    getMemoryInfo: () => ({ availableRamMb: 2048, availableStorageMb: 4096 }),
    isAutoTimeEnabled: () => true,
    getClock: () => ({ autoTime: true, utcOffsetMinutes: 330, now: Date.now(), serverTime: 0 }),
    noteServerTime: () => undefined,
    isGpsEnabled: () => true,
    openLocationSettings: () => undefined,
    getCurrentLocation: async () => ({ latitude: 28.6139, longitude: 77.209, latitudeText: '28.6139', longitudeText: '77.209', accuracy: 5, time: Date.now() }),
    capturePhoto: async () => null,
    capturePhotoFront: async () => null,
    // Not set up by a test: a picture that cannot be read is refused.
    greyPicture: async () => ({ width: 0, height: 0, grey: '', detail: '', detailSize: 0, focal35: 0 }),
    processImageInline: async () => ({ base64: 'INLINE', timeStamp: 'Oct 24, 2026 3:05 PM', width: 960, height: 1280 }),
    processImageInlineQuality: async () => ({ base64: 'INLINE', timeStamp: 'Oct 24, 2026 3:05 PM', width: 960, height: 1280 }),
    pickImage: async () => null,
    pickPdf: async () => null,
    processImage: async () => ({ photoPath: '/files/x.jpg', base64: 'B64', timeStamp: 'Oct 24, 2026 3:05 PM', width: 810, height: 1080 }),
    copyPdf: async () => '/files/x.pdf',
    readFileBase64: async () => '',
    deleteFile: (p: string) => (deletedFiles.push(p), true),
    fileExists: () => true,
    openImage: () => undefined,
    openPdf: () => undefined,
    // 2026-12-01: the Owner Video Byte's video (tests replace these with jest.spyOn on zedDevice()).
    captureVideo: async () => null,
    pickVideo: async () => null,
    openVideo: () => undefined,
    pickDate: async () => '2026-10-24',
    pickDateInRange: async () => '2026-10-24',
    pickTime: async () => ({ text: '10:30 AM', hour: 10, minute: 30 }),
    downloadFile: async (_url: string, name: string) => '/cache/downloads/' + name,
    setClipboard: () => undefined,
    hashPassword: (p: string, s: string, i: number) => pbkdf2Sync(p, Buffer.from(s, 'hex'), i, 32, 'sha256').toString('hex'),
    randomHex: (b: number) => randomBytes(b).toString('hex'),
    getPreference: () => null,
    setPreference: () => undefined,
    setPreferenceBoolean: () => undefined,
    removePreference: () => undefined,
  } as never);
}

export async function makeApp(server: FakeServer, dbs?: { db: SqlDb; mediaDb: SqlDb }, prefs = memoryPrefs()) {
  installFakeDevice();
  const db = dbs?.db ?? (await memoryDb());
  const mediaDb = dbs?.mediaDb ?? (await memoryDb());
  const http = new HttpClient({ fetchImpl: server.fetch });
  const api = new SaApi(ENVIRONMENTS.local, () => ({ version: '1.3', deviceInfo: DEVICE }), { rest: http, retrofit: http });
  const app = new SaApp({ db, mediaDb, environment: ENVIRONMENTS.local, versionName: '1.3', api, prefs });
  await app.init();
  registerHandlers(app);
  return { app, db, mediaDb, prefs };
}
