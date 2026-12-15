import type { PhotoData } from '../photo/photoData';
import { fileUri, PHOTO_DEFAULT, PHOTO_TO_SUBMIT } from '../photo/photoData';
import { zedDevice } from '../native';
import { textOf, type SqlDb, type SqlRow } from './types';

/**
 * The legacy Room photo table (database/AppDatabase "ZED_MSME_Media_DB", entity PhotoData, DAO PhotoDao).
 * The DDL is the one Room generates for that entity, so a new install has the same table and an updated
 * install keeps reading the legacy rows.
 */
export const PHOTOS_TABLE_DDL =
  'CREATE TABLE IF NOT EXISTS `photos_table` (`photoId` TEXT NOT NULL, `photo` TEXT, `name` TEXT, `photoPath` TEXT, ' +
  '`timeStamp` TEXT, `latitude` TEXT, `longitude` TEXT, `associatedId` TEXT, `status` INTEGER NOT NULL, ' +
  '`isPdf` INTEGER NOT NULL, PRIMARY KEY(`photoId`))';

function rowToPhoto(r: SqlRow): PhotoData {
  return {
    photoId: textOf(r.photoId) ?? '',
    photo: textOf(r.photo),
    name: textOf(r.name),
    photoPath: textOf(r.photoPath),
    timeStamp: textOf(r.timeStamp),
    latitude: textOf(r.latitude),
    longitude: textOf(r.longitude),
    associatedId: textOf(r.associatedId) ?? '',
    status: Number(r.status ?? 0),
    isPdf: Number(r.isPdf ?? 0) === 1,
  };
}

export class PhotoStore {
  constructor(private readonly db: SqlDb) {}

  async ensureSchema(): Promise<void> {
    await this.db.execute(PHOTOS_TABLE_DDL);
  }

  /** @Insert(onConflict = REPLACE) */
  async insert(p: PhotoData): Promise<void> {
    if (p.associatedId == null) throw new Error('associatedId is required'); // as the PhotoData constructor
    await this.db.execute(
      'INSERT OR REPLACE INTO `photos_table` (`photoId`,`photo`,`name`,`photoPath`,`timeStamp`,`latitude`,`longitude`,`associatedId`,`status`,`isPdf`) VALUES (?,?,?,?,?,?,?,?,?,?)',
      [
        p.photoId,
        p.photo ?? null,
        p.name ?? null,
        p.photoPath ?? null,
        p.timeStamp ?? null,
        p.latitude ?? null,
        p.longitude ?? null,
        p.associatedId,
        p.status ?? 0,
        p.isPdf ? 1 : 0,
      ],
    );
  }

  async get(photoId: string): Promise<PhotoData | null> {
    const res = await this.db.execute('SELECT * FROM photos_table WHERE photoId = ?', [photoId]);
    return res.rows[0] ? rowToPhoto(res.rows[0]) : null;
  }

  async delete(photoId: string): Promise<void> {
    await this.db.execute('DELETE FROM photos_table WHERE photoId = ?', [photoId]);
  }

  async deleteByAssociatedId(associatedId: string): Promise<void> {
    await this.db.execute('DELETE FROM photos_table WHERE associatedId = ?', [associatedId]);
  }

  async deleteAll(): Promise<void> {
    await this.db.execute('DELETE FROM photos_table');
  }

  async updateStatus(status: number, photoId: string): Promise<void> {
    await this.db.execute('UPDATE photos_table SET status = ? WHERE photoId = ?', [status, photoId]);
  }

  /** getSubmissionReadyData: status TO_SUBMIT, LIMIT 10. */
  async submissionReady(): Promise<PhotoData[]> {
    const res = await this.db.execute('SELECT * FROM photos_table WHERE status = ? LIMIT 10', [PHOTO_TO_SUBMIT]);
    return res.rows.map(rowToPhoto);
  }

  async byAssociatedId(associatedId: string): Promise<PhotoData[]> {
    const res = await this.db.execute('SELECT * FROM photos_table WHERE associatedId = ?', [associatedId]);
    return res.rows.map(rowToPhoto);
  }

  /** All photo files referenced by the table (used to find orphaned files after a logout clean-up). */
  async allPaths(): Promise<string[]> {
    const res = await this.db.execute('SELECT photoPath FROM photos_table WHERE photoPath IS NOT NULL');
    return res.rows.map(r => textOf(r.photoPath) ?? '').filter(Boolean);
  }

  /**
   * Utils.fillPhotos: the stored copies (with base64) of the given photos, in order; an error with the given
   * message when any is missing or has no file.
   */
  async fill(photos: PhotoData[], error: string): Promise<PhotoData[]> {
    const out: PhotoData[] = [];
    for (const p of photos) {
      let stored = await this.get(p.photoId);
      if (stored?.photoPath == null) stored = await this.recover(p);
      if (stored?.photoPath == null) throw new Error(error);
      out.push(stored);
    }
    return out;
  }

  /**
   * 2026-12-15 (the user: "Applicant is closing the non-conformance but getting this error"): the stored copies of the photos
   * that are still on the phone, in order; a photo deleted from the phone (row and file gone) is left out. The error only when
   * none is left.
   */
  async fillAvailable(photos: PhotoData[], error: string): Promise<PhotoData[]> {
    const out: PhotoData[] = [];
    for (const p of photos) {
      let stored = await this.get(p.photoId);
      if (stored?.photoPath == null) stored = await this.recover(p);
      if (stored?.photoPath != null) out.push(stored);
    }
    if (out.length === 0) throw new Error(error);
    return out;
  }

  /**
   * 2026-12-04 (the product owner: "captured pictures ... visible also. But getting this error"): a photo whose row is gone
   * from the table (a database set aside and made again, an older draft) while its file is still on the phone. The row is
   * made again from the file, so the photo is sent instead of asking for it again; null when the file is gone too.
   */
  private async recover(p: PhotoData): Promise<PhotoData | null> {
    const path = p.photoPath;
    if (!path) return null;
    try {
      if (!zedDevice().fileExists(path)) return null;
    } catch {
      return null;
    }
    // 2026-12-15: the phone's own file reader first (fetch of a file:// address fails on some Android phones).
    const base64 = p.isPdf ? null : ((await nativeBase64(path)) ?? (await readFileBase64(path)));
    if (!p.isPdf && !base64) return null;
    const row: PhotoData = { ...p, photo: base64, associatedId: p.associatedId || 'recovered', status: p.status ?? PHOTO_DEFAULT, isPdf: !!p.isPdf };
    try {
      await this.insert(row);
    } catch {
      // sent all the same
    }
    return row;
  }
}

/** The file's bytes as base64 through the app's native module; null when it cannot be read. */
async function nativeBase64(path: string): Promise<string | null> {
  try {
    return (await zedDevice().readFileBase64(path)) || null;
  } catch {
    return null;
  }
}

/** The file's bytes as base64 (fetch of the file:// address, then a FileReader); null when it cannot be read. */
export async function readFileBase64(path: string): Promise<string | null> {
  try {
    const blob = await (await fetch(fileUri(path))).blob();
    const dataUrl = await new Promise<string>((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result ?? ''));
      reader.onerror = () => reject(reader.error);
      reader.readAsDataURL(blob);
    });
    const comma = dataUrl.indexOf(',');
    const base64 = comma >= 0 ? dataUrl.slice(comma + 1) : '';
    return base64 || null;
  } catch {
    return null;
  }
}
