import { Component, computed, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { distanceM, distanceText } from '../case-overview/case-overview';
import { EVIDENCE_NAME_MAX, photoTime } from '../photo-caption';
import type { SiteTourGroup } from '../site-tour-cards';
import type { RemotePhoto } from './remote.api';

/** A picture the assessor adds to the site tour: its section's id ('' = "Other pictures"), its name and the JPEG. */
export interface TourUpload {
  section: string;
  name: string;
  image: string;
}

const OTHER = '__other';

/** What a site tour picture is called: its own name after the section's, else the section's title. */
export function tourPictureName(name: string | null | undefined, section: string | null): string {
  const n = (name ?? '').trim();
  if (!section) return n || otherTitle();
  const rest = n.replace(/^\d+\.\s+/, '');
  const own = rest.toLowerCase().startsWith(section.toLowerCase()) ? rest.slice(section.length).replace(/^\s*-\s*/, '').trim() : rest;
  return own || section;
}

export function otherTitle(): string {
  return t('staff.tourPicker.other', 'Other pictures');
}

/** Any picture the browser can read, as a JPEG of at most 1920 px (the site tour keeps JPEG files). */
export async function toJpeg(file: Blob): Promise<string> {
  const picture = await createImageBitmap(file);
  const scale = Math.min(1, 1920 / Math.max(picture.width, picture.height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.max(1, Math.round(picture.width * scale));
  canvas.height = Math.max(1, Math.round(picture.height * scale));
  canvas.getContext('2d')!.drawImage(picture, 0, 0, canvas.width, canvas.height);
  picture.close();
  return canvas.toDataURL('image/jpeg', 0.85);
}

/**
 * 2026-12-30 (rule 59, the user's approved design): the unit's site tour pictures by section, with "Other pictures" last, to give an
 * evidence its pictures ("Pictures for: Safety policy"); the assessor can also add a picture to the open section. With
 * <code>choosing</code> false it only adds pictures (the Site Tour tab).
 */
@Component({
  selector: 'zed-tour-picker',
  imports: [FormsModule, TextPipe],
  template: `
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="tourPickTitle" (keydown.escape)="!busy() && closed.emit()">
      <div class="modal-dialog tp-dialog">
        <div class="modal-content tp">
          <div class="tp-head">
            <div class="tp-ht"><h5 id="tourPickTitle">{{ heading() }}</h5>@if (sub()) { <span>{{ sub() }}</span> }</div>
            <button type="button" class="btn-close btn-close-white" [attr.aria-label]="'Close' | t: 'staff.tourPicker.closeAria'" [disabled]="busy()" (click)="closed.emit()"></button>
          </div>
          <div class="tp-body">
            <nav class="tp-nav" [attr.aria-label]="'Site tour sections' | t: 'staff.tourPicker.navAria'">
              @for (s of sections(); track s.key) {
                <button type="button" class="tp-s" [class.on]="s.key === current().key" [attr.aria-pressed]="s.key === current().key" [attr.data-tour-section]="s.key" (click)="open.set(s.key)">
                  <span class="tp-no">{{ s.number ?? '·' }}</span><b>{{ s.title }}</b><em>{{ s.photos.length }}</em>
                </button>
              }
            </nav>
            <div class="tp-grid">
              @for (p of current().photos; track p.id) {
                <button type="button" class="tp-tile" [class.on]="chosen().includes(p.id)" [attr.aria-pressed]="chosen().includes(p.id)" [disabled]="!choosing()" [attr.data-tour-photo]="p.id" (click)="toggle(p.id)">
                  <span class="tp-img">@if (p.url) { <img [src]="p.url" [alt]="p.name" loading="lazy" /> }
                    @if (chosen().includes(p.id)) { <span class="tp-tick" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="m5 12 5 5 9-10" /></svg></span> }</span>
                  <b>{{ p.name }}</b><small>{{ p.detail }}</small>
                </button>
              } @empty {
                <p class="tp-none">{{ 'No picture in this section yet. New pictures from the unit show here by themselves.' | t: 'staff.tourPicker.empty' }}</p>
              }
            </div>
          </div>
          @if (draft(); as d) {
            <div class="tp-new" data-new-picture>
              <img [src]="d" [alt]="'New picture' | t: 'staff.tourPicker.new.alt'" />
              <label class="tp-nl"><span>{{ 'Name of the picture (optional)' | t: 'staff.tourPicker.new.name' }}</span>
                <input class="form-control" [maxlength]="nameMax" [ngModel]="name()" (ngModelChange)="name.set($event)" /></label>
              <span class="tp-to">{{ 'Goes to: {section}' | t: 'staff.tourPicker.new.to' : { section: target().title } }}</span>
              <span class="tp-nb"><button type="button" class="btn btn-default btn-sm" [disabled]="busy()" (click)="draft.set('')">{{ 'Cancel' | t: 'staff.tourPicker.new.cancelButton' }}</button>
                <button type="button" class="btn btn-primary btn-sm" data-add-picture [disabled]="busy()" (click)="add()">{{ 'Add picture' | t: 'staff.tourPicker.new.addButton' }}</button></span>
            </div>
          }
          @if (problem() || error()) { <div class="alert alert-danger tp-err" role="alert">{{ problem() || error() }}</div> }
          <div class="tp-foot">
            <span class="tp-count" data-picked>{{ choosing() ? countText() : '' }}</span>
            <label class="btn btn-default" [class.disabled]="busy()">{{ 'Upload a new picture' | t: 'staff.tourPicker.uploadButton' }}<input type="file" class="visually-hidden" accept="image/*" [disabled]="busy()" data-tour-file (change)="pick($any($event.target))" /></label>
            @if (choosing()) {
              <button type="button" class="btn btn-primary" data-use-pictures [disabled]="busy() || !changed()" (click)="use.emit(chosen())">{{ chosen().length === 1 ? ('Use this picture' | t: 'staff.tourPicker.useOneButton')
                : chosen().length ? ('Use these pictures' | t: 'staff.tourPicker.useButton') : ('Save without a picture' | t: 'staff.tourPicker.useNoneButton') }}</button>
            }
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop show"></div>
  `,
  styles: `
    .modal > .modal-dialog.tp-dialog { max-width: 900px; width: calc(100% - 24px); margin-left: auto; margin-right: auto; }
    .tp { border: 0; border-radius: 12px; overflow: hidden; }
    .tp-head { display: flex; align-items: flex-start; gap: 12px; padding: 12px 16px; background: var(--zt-dark, #24666b); color: #fff; }
    .tp-ht { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .tp-ht h5 { margin: 0; font-size: 15px; font-weight: 700; color: #fff; }
    .tp-ht span { display: block; margin-top: 2px; font-size: 12.5px; }
    .tp-body { display: grid; grid-template-columns: 240px minmax(0, 1fr); }
    .tp-nav { padding: 8px; border-right: 1px solid #e0eaea; max-height: 56vh; overflow-y: auto; }
    .tp-s { display: flex; align-items: flex-start; gap: 8px; width: 100%; padding: 8px; border: 0; border-radius: 8px; background: none; color: var(--zt-ink, #1d3336); font-size: 12.5px; line-height: 1.4; text-align: left; }
    .tp-s:hover { background: #f1f7f7; }
    .tp-s.on { background: #dff0ef; color: #174f53; }
    .tp-no { flex: none; min-width: 18px; text-align: center; font-weight: 700; }
    .tp-s b { flex: 1; min-width: 0; font-weight: 500; overflow-wrap: anywhere; }
    .tp-s em { flex: none; font-style: normal; font-weight: 700; }
    .tp-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); align-content: start; gap: 12px; padding: 14px; min-height: 180px; max-height: 56vh; overflow-y: auto; }
    .tp-tile { display: block; min-width: 0; padding: 0 0 7px; border: 1px solid #dbe5e6; border-radius: 10px; overflow: hidden; background: #fff; color: var(--zt-ink, #1d3336); font-size: 12.5px; line-height: 1.4; text-align: left; }
    .tp-tile.on { border-color: #24666b; box-shadow: 0 0 0 1px #24666b; }
    .tp-img { position: relative; display: block; height: 100px; margin-bottom: 6px; background: #e4ebec; }
    .tp-img img { width: 100%; height: 100%; object-fit: cover; }
    .tp-tick { position: absolute; top: 7px; right: 7px; display: grid; place-items: center; width: 22px; height: 22px; border-radius: 50%; background: #24666b; color: #fff; }
    .tp-tick svg { width: 14px; height: 14px; fill: none; stroke: currentColor; stroke-width: 2.5; stroke-linecap: round; stroke-linejoin: round; }
    .tp-tile b, .tp-tile small { display: block; padding: 0 9px; overflow-wrap: anywhere; }
    .tp-tile small { margin-top: 2px; font-size: 11.5px; color: #546a70; }
    .tp-none { grid-column: 1 / -1; margin: 0; font-size: 13px; color: #5c7072; }
    .tp-new { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 10px 14px; padding: 11px 14px; border-top: 1px solid #e0eaea; background: #f6fafa; font-size: 12.5px; }
    .tp-new img { width: 64px; height: 64px; border-radius: 8px; object-fit: cover; }
    .tp-nl { flex: 1 1 220px; margin: 0; font-weight: 500; }
    .tp-nl span { display: block; margin-bottom: 4px; }
    .tp-to { flex: 0 1 auto; min-width: 0; padding-bottom: 8px; overflow-wrap: anywhere; }
    .tp-nb { display: flex; gap: 8px; padding-bottom: 3px; }
    .tp-err { margin: 0 14px 10px; font-size: 13px; }
    .tp-foot { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; padding: 11px 14px; border-top: 1px solid #e0eaea; font-size: 12.5px; }
    .tp-foot label { margin: 0; }
    .tp-count { margin-right: auto; }
    @media (max-width: 700px) { .tp-body { grid-template-columns: minmax(0, 1fr); } .tp-nav { max-height: 190px; border-right: 0; border-bottom: 1px solid #e0eaea; } .tp-grid { max-height: none; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); } }
  `,
})
export class TourPicker {
  readonly heading = input('');
  readonly sub = input('');
  readonly groups = input<readonly SiteTourGroup[]>([]);
  readonly photos = input<readonly RemotePhoto[]>([]);
  /** The site tour pictures the evidence has now. */
  readonly selected = input<readonly number[]>([]);
  readonly max = input(1);
  readonly choosing = input(true);
  readonly busy = input(false);
  readonly error = input('');
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** A picture just added: it is chosen too (when there is room for it). */
  readonly added = input<number | null>(null);
  readonly use = output<number[]>();
  readonly upload = output<TourUpload>();
  readonly closed = output<void>();

  protected readonly nameMax = EVIDENCE_NAME_MAX;
  protected readonly open = signal('');
  protected readonly draft = signal('');
  protected readonly name = signal('');
  protected readonly problem = signal('');
  private readonly start = linkedSignal<{ s: readonly number[]; a: number | null }, number[]>({
    source: () => ({ s: this.selected(), a: this.added() }),
    computation: (now, before) => {
      const list = before && before.source.s.join() === now.s.join() ? before.value : [...now.s];
      if (now.a === null || list.includes(now.a) || before?.source.a === now.a) return list;
      return this.max() === 1 ? [now.a] : list.length < this.max() ? [...list, now.a] : list;
    },
  });
  protected readonly chosen = this.start.asReadonly();
  protected readonly changed = computed(() => {
    const a = this.chosen();
    const b = this.selected();
    return a.length !== b.length || a.some((x) => !b.includes(x));
  });

  protected readonly sections = computed(() => {
    const tile = (p: RemotePhoto, section: string | null) => ({ id: p.id, url: p.url, name: tourPictureName(p.name, section), detail: this.detail(p) });
    const used = new Set<number>();
    const list = this.groups().map((g) => {
      const photos = this.photos().filter((p) => g.photoIds.includes(p.id));
      photos.forEach((p) => used.add(p.id));
      return { key: g.id, number: g.number as number | null, title: g.title, max: g.max, photos: photos.map((p) => tile(p, g.title)) };
    });
    return [...list, { key: OTHER, number: null, title: otherTitle(), max: 0, photos: this.photos().filter((p) => !used.has(p.id)).map((p) => tile(p, null)) }];
  });
  /** The section open: the one clicked, else that of the picture chosen, else the first with pictures. */
  protected readonly current = computed(() => {
    const list = this.sections();
    return list.find((s) => s.key === this.open()) ?? list.find((s) => s.photos.some((p) => this.selected().includes(p.id))) ?? list.find((s) => s.photos.length) ?? list[0];
  });
  /** Where a new picture goes: the open section, or "Other pictures" when that one is full. */
  protected readonly target = computed(() => {
    const c = this.current();
    return c.key === OTHER || c.photos.length < c.max ? c : this.sections().at(-1)!;
  });

  private detail(p: RemotePhoto): string {
    const u = this.unit();
    const [lat, lng] = [Number(p.latitude), Number(p.longitude)];
    const away = u && p.latitude && p.longitude && Number.isFinite(lat) && Number.isFinite(lng) ? distanceM(u, { lat, lng }) : null;
    return [photoTime(p.takenAt || p.createdDate), away === null ? '' : t('staff.tourPicker.fromUnit', '{distance} from the unit', { distance: distanceText(away) })].filter(Boolean).join(' · ');
  }

  protected countText(): string {
    const n = this.chosen().length;
    return n === 1 ? t('staff.tourPicker.countOne', '1 picture selected') : t('staff.tourPicker.count', '{count} pictures selected', { count: n });
  }

  /** One picture: the click replaces it; more: up to the most the evidence can have. */
  protected toggle(id: number): void {
    this.problem.set('');
    const list = this.chosen();
    if (list.includes(id)) this.start.set(list.filter((x) => x !== id));
    else if (this.max() === 1) this.start.set([id]);
    else if (list.length < this.max()) this.start.set([...list, id]);
    else this.problem.set(t('staff.tourPicker.tooMany', 'At most {max} pictures can be chosen here.', { max: this.max() }));
  }

  protected async pick(box: HTMLInputElement): Promise<void> {
    const file = box.files?.[0];
    box.value = '';
    this.problem.set('');
    if (!file) return;
    try {
      this.draft.set(await toJpeg(file));
      this.name.set('');
    } catch {
      this.problem.set(t('staff.tourPicker.notPicture', 'This file is not a picture. Please choose a JPG or PNG picture.'));
    }
  }

  protected add(): void {
    const s = this.target();
    this.upload.emit({ section: s.key === OTHER ? '' : s.key, name: this.name().trim(), image: this.draft() });
  }

  /** The picture was saved: the form closes. */
  saved(): void {
    this.draft.set('');
    this.name.set('');
  }
}
