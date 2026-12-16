import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, OnDestroy, effect, inject, input, signal, untracked } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { withApiBase } from '../../api-base';
import { TextPipe, t } from '../../content/page-text';

/** GET /api/staff/face-photos/{userId}/info. */
export interface FacePhotoInfo {
  url: string | null;
  /** "Upload" (the form) or "Training" (the training portal's photo, the fallback). */
  source: string | null;
  date: string | null;
}

export const FACE_PHOTOS_URL = '/api/staff/face-photos';
export const FACE_PHOTO_MAX_BYTES = 5 * 1024 * 1024;
const FACE_PHOTO_TYPES = ['image/jpeg', 'image/png'];

/** The chosen file's problem (type or size), or null. */
export function facePhotoProblem(file: File): string | null {
  if (!FACE_PHOTO_TYPES.includes(file.type)) return t('staff.facePhoto.error.type', 'Please choose a JPEG or PNG photo.');
  if (file.size > FACE_PHOTO_MAX_BYTES) return t('staff.facePhoto.error.size', 'The photo must be 5 MB or smaller.');
  return null;
}

/**
 * 2026-12-04 (the user): the registered photo of an assessor / consultant (the reference of the punch selfie face check of the
 * ZED SA and ZED Consultant apps). Shows the current photo (the form's upload, else the training portal's); without one, an
 * editor chooses a JPEG or PNG (up to 5 MB, one face; the server checks it), once only (2026-12-15: no Replace). A saved user's photo is uploaded at once; a new user's is kept
 * until the form is created and then sent with uploadFor(newUserId).
 */
@Component({
  selector: 'zed-face-photo',
  imports: [DatePipe, TextPipe],
  template: `
    <section class="zed-card fp-card" data-face-photo>
      <h4 class="fp-head">{{ 'Registered photo' | t: 'staff.facePhoto.title' }}</h4>
      <div class="fp-body">
        <div class="fp-frame">
          @if (preview() || info()?.url; as src) {
            <!-- 2026-12-15 (the user: "Not able to see the full picture"): the whole photo, opened in full size on a click. -->
            <a class="fp-open" [href]="preview() || src" target="_blank" rel="noopener"><img [src]="preview() || src" [alt]="'Registered photo' | t: 'staff.facePhoto.alt'" /></a>
          } @else {
            <span class="fp-none">{{ 'No photo' | t: 'staff.facePhoto.none' }}</span>
          }
        </div>
        <div class="fp-text">
          @if (preview()) {
            <p>{{ userId() ? ('Not saved yet.' | t: 'staff.facePhoto.pendingSaved') : ('Saved when the form is created.' | t: 'staff.facePhoto.pendingNew') }}</p>
          } @else if (info()?.url) {
            <p>{{ info()?.source === 'Training' ? ('From the training portal' | t: 'staff.facePhoto.fromTraining') : ('Uploaded on {date}' | t: 'staff.facePhoto.uploadedOn' : { date: (info()?.date | date: 'd MMM y') ?? '' }) }}</p>
          } @else {
            <p>{{ 'Without a photo the punch selfies are not matched.' | t: 'staff.facePhoto.noneNote' }}</p>
          }
          <p class="fp-note">{{ 'The punch-in and punch-out selfies of the app are matched with this photo.' | t: 'staff.facePhoto.note' }}</p>
          <!-- 2026-12-15 (the user): no Replace. The photo comes through the training portal's API or is uploaded once only;
               before saving, another file may still be chosen. -->
          @if (editable() && !info()?.url) {
            <label class="btn btn-secondary btn-sm fp-pick" [class.disabled]="busy()">
              {{ 'Upload photo' | t: 'staff.facePhoto.uploadButton' }}
              <input type="file" accept="image/jpeg,image/png" [disabled]="busy()" (change)="chosen($event)" />
            </label>
            @if (preview() && userId()) {
              <button type="button" class="btn btn-primary btn-sm" [disabled]="busy()" (click)="save()">{{ 'Save photo' | t: 'staff.facePhoto.saveButton' }}</button>
            }
            <small class="fp-hint">{{ 'JPEG or PNG, up to 5 MB, the face alone and clearly visible.' | t: 'staff.facePhoto.hint' }}</small>
          }
          @if (error()) { <p class="fp-error" role="alert">{{ error() }}</p> }
          @if (message()) { <p class="fp-ok" role="status">{{ message() }}</p> }
        </div>
      </div>
    </section>
  `,
  styles: `
    .fp-card { padding: 16px; }
    .fp-head { font-size: 15px; font-weight: 700; color: var(--zt-ink); margin: 0 0 10px; }
    .fp-body { display: flex; gap: 14px; align-items: flex-start; flex-wrap: wrap; }
    .fp-frame { flex: 0 0 150px; height: 190px; border: 1px solid #dfe9ea; border-radius: 10px; background: #f6f9f9; display: grid; place-items: center; overflow: hidden; }
    .fp-open { display: block; width: 100%; height: 100%; }
    .fp-frame img { width: 100%; height: 100%; object-fit: contain; }
    .fp-none { font-size: 12px; color: #6b7b7c; }
    .fp-text { flex: 1 1 160px; min-width: 0; font-size: 13px; color: #34494b; }
    .fp-text p { margin: 0 0 6px; overflow-wrap: anywhere; }
    .fp-note, .fp-hint { font-size: 12px; color: #5f6f70; }
    .fp-hint { display: block; margin-top: 6px; }
    .fp-pick { position: relative; overflow: hidden; margin-right: 6px; }
    .fp-pick input { position: absolute; inset: 0; opacity: 0; cursor: pointer; }
    .fp-error { color: #b42318; font-weight: 600; }
    .fp-ok { color: #1e6b3a; font-weight: 600; }
  `,
})
export class FacePhotoPanel implements OnDestroy {
  private readonly http = inject(HttpClient);

  /** The saved user (null on the add form). */
  readonly userId = input<string | null>(null);
  readonly editable = input(false);

  protected readonly info = signal<FacePhotoInfo | null>(null);
  protected readonly preview = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  private file: File | null = null;

  constructor() {
    effect(() => {
      const id = this.userId();
      untracked(() => void this.load(id));
    });
  }

  ngOnDestroy(): void {
    this.clearPreview();
  }

  /** A file is waiting to be uploaded (the add form sends it after the create). */
  get pending(): boolean {
    return !!this.file;
  }

  protected chosen(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    input.value = '';
    this.error.set('');
    this.message.set('');
    if (!file) return;
    const problem = facePhotoProblem(file);
    if (problem) {
      this.error.set(problem);
      return;
    }
    this.clearPreview();
    this.file = file;
    this.preview.set(URL.createObjectURL(file));
  }

  protected async save(): Promise<void> {
    const id = this.userId();
    if (id) await this.uploadFor(id);
  }

  /** Uploads the chosen photo for this user; null when saved or nothing was chosen, else the refusal (no face, ...), also shown here. */
  async uploadFor(userId: string): Promise<string | null> {
    if (!this.file) return null;
    const form = new FormData();
    form.append('file', this.file, this.file.name);
    this.busy.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(`${FACE_PHOTOS_URL}/${encodeURIComponent(userId)}`, form));
      this.file = null;
      this.clearPreview();
      this.message.set(r.message);
      await this.load(userId);
      return null;
    } catch (err) {
      const message = apiErrorMessage(err);
      this.error.set(message);
      return message;
    } finally {
      this.busy.set(false);
    }
  }

  private clearPreview(): void {
    const url = this.preview();
    if (url) URL.revokeObjectURL(url);
    this.preview.set(null);
  }

  private async load(userId: string | null): Promise<void> {
    if (!userId) {
      this.info.set(null);
      return;
    }
    try {
      const info = await firstValueFrom(this.http.get<FacePhotoInfo>(`${FACE_PHOTOS_URL}/${encodeURIComponent(userId)}/info`));
      this.info.set({ ...info, url: info.url ? withApiBase(info.url) : null });
    } catch {
      this.info.set(null);
    }
  }
}
