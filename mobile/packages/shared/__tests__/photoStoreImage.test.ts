import { setZedDeviceForTesting } from '../src/native';
import { isRequestBusy, PHOTO_SAVE_FAILED, storeImage, type CaptureContext } from '../src/photo/photoCapture';
import type { PhotoStore } from '../src/db/photoStore';
import type { PhotoData } from '../src/photo/photoData';

// 2026-12-04 ("it should capture pictures properly"): a photo that cannot be processed or stored is said, never dropped
// silently; the camera's temporary file is always removed; a re-capture replaces its row in one step.

function setup(processImage: () => Promise<unknown>, insert?: (p: PhotoData) => Promise<void>) {
  const deleted: string[] = [];
  const rows: PhotoData[] = [];
  const store = {
    insert: insert ?? (async (p: PhotoData) => void rows.push(p)),
    delete: jest.fn(async () => undefined),
  } as unknown as PhotoStore;
  setZedDeviceForTesting({
    isAutoTimeEnabled: () => true,
    processImage,
    deleteFile: (p: string) => (deleted.push(p), true),
  } as never);
  const ctx: CaptureContext = { store, loginId: 'L1', associatedId: 'A1', coords: { latitude: '28.1', longitude: '77.2' } as never };
  return { ctx, deleted, rows, store };
}

afterEach(() => setZedDeviceForTesting(null));

describe('storeImage', () => {
  it('reports a photo that could not be processed (out of memory, unreadable) instead of "cancelled"', async () => {
    const { ctx, deleted, rows } = setup(async () => {
      throw Object.assign(new Error('PROCESS_FAILED'), { code: 'PROCESS_FAILED' });
    });
    const outcome = await storeImage(ctx, 'content://x/1', '/cache/SharedDocs/Geostat_1.jpg');
    expect(outcome).toEqual({ kind: 'error', message: PHOTO_SAVE_FAILED, alert: true });
    expect(rows).toHaveLength(0);
    expect(deleted).toEqual(['/cache/SharedDocs/Geostat_1.jpg']);
  });

  it('removes the processed file and reports when the row cannot be stored', async () => {
    const { ctx, deleted } = setup(
      async () => ({ photoPath: '/files/p.jpg', base64: 'B64', timeStamp: 'Dec 04, 2026 3:05 PM', width: 1080, height: 810 }),
      async () => {
        throw new Error('disk full');
      },
    );
    const outcome = await storeImage(ctx, 'content://x/1', '/cache/t.jpg');
    expect(outcome.kind).toBe('error');
    expect(deleted).toEqual(['/files/p.jpg', '/cache/t.jpg']);
  });

  it('replaces a re-captured photo in one insert (same id, the old row not deleted first)', async () => {
    const { ctx, rows, store, deleted } = setup(async () => ({ photoPath: '/files/new.jpg', base64: 'B64', timeStamp: 'Dec 04, 2026 3:05 PM', width: 810, height: 1080 }));
    const outcome = await storeImage(ctx, 'content://x/1', '/cache/t.jpg', 'OLD-ID');
    expect(outcome.kind).toBe('added');
    expect(rows).toEqual([expect.objectContaining({ photoId: 'OLD-ID', photoPath: '/files/new.jpg', photo: 'B64', associatedId: 'A1' })]);
    expect(store.delete).not.toHaveBeenCalled();
    expect(deleted).toEqual(['/cache/t.jpg']);
  });

  it('knows the native "another request is open" refusal', () => {
    expect(isRequestBusy(Object.assign(new Error('busy'), { code: 'BUSY' }))).toBe(true);
    expect(isRequestBusy(Object.assign(new Error('x'), { code: 'CAPTURE_EMPTY' }))).toBe(false);
    expect(isRequestBusy(null)).toBe(false);
  });
});
