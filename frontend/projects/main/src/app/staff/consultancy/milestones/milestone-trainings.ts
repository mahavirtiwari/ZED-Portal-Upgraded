import { NgTemplateOutlet } from '@angular/common';
import { Component, TemplateRef, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../../content/page-text';
import { PhotoGeo } from '../../photo-caption';
import type { MilestonePhoto } from './milestones.api';

type Row = Record<string, unknown>;

/** A training of the milestone page: Training on ZED (the lead's) or training on the handholding plan (each consultant's). */
interface TrainingItem {
  key: string;
  kind: 'zed' | 'plan';
  row: Row;
  milestone: number;
  /** lead / co for the plan trainings (AssessorRank); the ZED training is the lead's. */
  role: 'lead' | 'co';
  photos: MilestonePhoto[];
  sheets: MilestonePhoto[];
}

const str = (r: Row, k: string): string => (r[k] === null || r[k] === undefined ? '' : String(r[k]));
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/**
 * 2026-12-14 (the user chose option A, "like the Site Tour"): the Trainings tab of the handholding milestone page. A Milestone
 * 1 / 2 / 3 switch; the milestone's trainings listed on the left (Training on ZED, then the handholding plan training of each
 * consultant, lead or co); the chosen one on the right with its facts as tiles, the training photo and attendance sheet large
 * with where and when they were taken, and the consultant remark (Edit where the page allows it, in the page's own editor).
 * 2026-12-15 (the user, approved mock-up): dark teal as on the other tabs (switch, chosen training, heading band), "✓ Recorded",
 * the caption as a light shade with latitude and longitude, "Recorded in app" short, the remark without "•" and no side line.
 */
@Component({
  selector: 'zed-milestone-trainings',
  imports: [NgTemplateOutlet, TextPipe, PhotoGeo],
  template: `
    <div class="mtr-top">
      <span class="mtr-seg" role="group" [attr.aria-label]="'Milestone' | t: 'staff.milestoneTrainings.switchAria'">
        @for (n of milestones(); track n) {
          <button type="button" [class.on]="shownMilestone() === n" [attr.aria-pressed]="shownMilestone() === n" [disabled]="!countAt(n)"
                  [attr.data-training-milestone]="n" (click)="pickMilestone(n)">{{ 'Milestone {n}' | t: 'staff.milestoneTrainings.milestone' : { n } }}</button>
        }
      </span>
      @if (list().length) {
        <span class="mtr-chip ok" data-training-count>✓&nbsp;@if (list().length === 1) { {{ '1 training recorded' | t: 'staff.milestoneTrainings.countOne' }} } @else { {{ '{count} trainings recorded' | t: 'staff.milestoneTrainings.count' : { count: list().length } }} }</span>
      }
    </div>

    @if (!list().length) {
      <p class="mtr-empty" data-training-empty>{{ 'No training recorded yet.' | t: 'staff.milestoneTrainings.empty' }}</p>
    } @else {
      <div class="mtr-grid">
        <nav class="mtr-list" [attr.aria-label]="'Trainings' | t: 'staff.milestoneTrainings.listAria'">
          @for (g of groups(); track g.kind) {
            <div class="mtr-k mtr-gh">{{ g.kind === 'zed' ? ('Training on ZED' | t: 'staff.milestoneTrainings.zedTitle') : ('Handholding implementation plan' | t: 'staff.milestoneTrainings.planTitle') }}</div>
            @for (it of g.items; track it.key) {
              <button type="button" class="mtr-it" [class.on]="cur()?.key === it.key" [attr.aria-current]="cur()?.key === it.key ? 'true' : null"
                      [attr.data-training]="it.key" (click)="picked.set(it.key)">
                <span class="mtr-th">@if (it.photos[0]?.url; as u) { <img [src]="u" alt="" /> }</span>
                <span class="mtr-it-b">
                  <b>{{ it.kind === 'zed' ? ('Training on ZED' | t: 'staff.milestoneTrainings.zedTitle') : roleText(it.role) }}</b>
                  <small>{{ consultant(it) }} · {{ heldShort(it) }}</small>
                </span>
              </button>
            }
          }
        </nav>

        @if (cur(); as it) {
          <section class="mtr-det" [attr.data-training-detail]="it.key">
            <!-- 2026-12-15 (the user, approved mock-up): the heading as a dark band, as on the other tabs, with "Recorded". -->
            <div class="mtr-dh">
              <h5>{{ it.kind === 'zed' ? ('Training on ZED' | t: 'staff.milestoneTrainings.zedTitle') : ('Training on handholding implementation plan' | t: 'staff.milestoneTrainings.planLong') }}</h5>
              <span class="mtr-chip" [class]="it.role" data-training-role>{{ roleText(it.role) }}@if (consultant(it)) { · {{ consultant(it) }} }</span>
              <span class="mtr-chip ok" data-training-recorded>✓&nbsp;{{ 'Recorded' | t: 'staff.milestoneTrainings.recordedChip' }}</span>
            </div>
            <div class="mtr-body">
            <div class="mtr-facts">
              <div><span class="mtr-k">{{ 'Topic' | t: 'staff.milestoneTrainings.topic' }}</span><b data-training-topic>{{ val(it.row, 'TrainingTopic') }}</b></div>
              <div><span class="mtr-k">{{ 'Held on' | t: 'staff.milestoneTrainings.heldOn' }}</span><b>{{ heldDate(it.row) }}</b></div>
              <div><span class="mtr-k">{{ 'Time' | t: 'staff.milestoneTrainings.time' }}</span><b>{{ val(it.row, 'TrainingTime') }}</b></div>
              <div><span class="mtr-k">{{ 'Recorded in app' | t: 'staff.milestoneTrainings.recorded' }}</span><b data-training-recorded-at>{{ recordedShort(it.row) }}</b></div>
            </div>
            <div class="mtr-gal">
              @for (p of it.photos; track $index) {
                <ng-container [ngTemplateOutlet]="pic" [ngTemplateOutletContext]="{ $implicit: p, tag: ('Training photo' | t: 'staff.milestoneTrainings.photo') }" />
              } @empty {
                <div class="mtr-miss">{{ 'No training photo' | t: 'staff.milestoneTrainings.noPhoto' }}</div>
              }
              @for (p of it.sheets; track $index) {
                <ng-container [ngTemplateOutlet]="pic" [ngTemplateOutletContext]="{ $implicit: p, tag: ('Attendance sheet' | t: 'staff.milestoneTrainings.sheet') }" />
              } @empty {
                <div class="mtr-miss">{{ 'No attendance sheet' | t: 'staff.milestoneTrainings.noSheet' }}</div>
              }
            </div>
            <div class="mtr-quote" data-training-remark>
              <span class="mtr-k">{{ 'Consultant remark' | t: 'staff.milestoneTrainings.remark' }}</span>
              @if (editor() && editingId() !== null && String(editingId()) === str(it.row, 'Id')) {
                <ng-container [ngTemplateOutlet]="editor()!" />
              } @else {
                <div class="mtr-q">
                  <p>{{ remark(it.row) }}</p>
                  @if (it.row['Editable'] === true) {
                    <button type="button" class="btn mtr-edit" (click)="edit.emit(it.row)">{{ 'Edit remark' | t: 'staff.milestoneTrainings.edit' }}</button>
                  }
                </div>
              }
            </div>
            </div>
          </section>
        }
      </div>
    }

    <ng-template #pic let-p let-tag="tag">
      <figure class="mtr-pic" data-training-photo>
        @if (p.url) {
          <button type="button" class="mtr-open" (click)="openImage.emit(p.url)"><img [src]="p.url" [alt]="tag" /></button>
        } @else {
          <span class="mtr-open mtr-na">{{ 'Photo not available' | t: 'staff.milestoneTrainings.noFile' }}</span>
        }
        <span class="mtr-tag">{{ tag }}</span>
        <zed-photo-geo [taken]="p.takenAt || p.createdDate" [received]="p.createdDate" [lat]="p.latitude" [lng]="p.longitude" [unit]="unit()" [shade]="true" />
      </figure>
    </ng-template>
  `,
  styles: `
    :host { display: block; }
    .mtr-top { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 10px; margin: 0 0 16px; }
    .mtr-seg { display: inline-flex; background: #eef4f4; border-radius: 10px; padding: 3px; gap: 2px; }
    .mtr-seg button { border: 0; background: none; border-radius: 8px; padding: 6px 14px; font-size: 13px; font-weight: 600; color: #3d5559; }
    .mtr-seg button.on { background: var(--zt-dark); color: #fff; }
    .mtr-seg button:disabled { color: #9aaeb0; cursor: not-allowed; }
    .mtr-chip { display: inline-flex; align-items: center; font-size: 12px; font-weight: 600; border-radius: 999px; padding: 3px 10px; }
    .mtr-chip.ok { background: #e2f4e7; color: #1e6b34; }
    .mtr-chip.lead { background: var(--zt-tint); color: var(--zt-dark); }
    .mtr-chip.co { background: #f1ecfa; color: #5b3f99; }
    .mtr-k { display: block; font-size: 11px; font-weight: 700; letter-spacing: 0.5px; text-transform: uppercase; color: #5c7072; }
    .mtr-empty { margin: 0; padding: 16px; border: 1px dashed #b5c6c7; border-radius: 12px; color: #5c7072; font-size: 13.5px; }
    .mtr-grid { display: grid; grid-template-columns: 290px minmax(0, 1fr); gap: 20px; align-items: start; }
    .mtr-list { display: flex; flex-direction: column; gap: 8px; position: sticky; top: 90px; }
    .mtr-gh { margin: 6px 0 0; }
    .mtr-gh ~ .mtr-gh { margin-top: 12px; }
    .mtr-it { display: grid; grid-template-columns: 46px minmax(0, 1fr); gap: 10px; align-items: center; width: 100%; text-align: left; border: 1px solid #e2eaeb; border-radius: 12px; padding: 8px 10px; background: #fff; color: var(--zt-ink); }
    .mtr-it:hover { background: #f6fafa; }
    .mtr-it.on { border: 2px solid var(--zt-dark); padding: 7px 9px; background: var(--zt-dark); color: #fff; }
    .mtr-it.on small { color: var(--zt-soft); }
    .mtr-th { width: 46px; height: 46px; border-radius: 9px; overflow: hidden; background: #dbe6e7; }
    .mtr-th img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .mtr-it-b { min-width: 0; overflow-wrap: anywhere; }
    .mtr-it-b b { display: block; font-size: 13.5px; }
    .mtr-it-b small { font-size: 12px; color: #5c7072; }
    .mtr-det { border: 1px solid #dfe9ea; border-radius: 12px; overflow: hidden; background: #fff; }
    .mtr-dh { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding: 11px 16px; background: var(--zt-dark); }
    .mtr-dh h5 { margin: 0; font-size: 17px; font-weight: 700; color: #fff; }
    .mtr-dh .mtr-chip.lead, .mtr-dh .mtr-chip.co { background: #fff; }
    .mtr-body { padding: 14px 16px; }
    .mtr-facts { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; margin: 0 0 16px; }
    .mtr-facts div { background: #f5f9f9; border-radius: 12px; padding: 10px 12px; min-width: 0; overflow-wrap: anywhere; }
    .mtr-facts b { display: block; margin-top: 3px; font-size: 14px; font-weight: 600; color: var(--zt-ink); }
    .mtr-gal { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 14px; margin: 0 0 16px; }
    .mtr-pic { position: relative; margin: 0; aspect-ratio: 4 / 3; border-radius: 12px; overflow: hidden; background: #e8efef; }
    .mtr-open { display: block; width: 100%; height: 100%; padding: 0; border: 0; background: none; }
    .mtr-open img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .mtr-na { display: grid; place-items: center; font-size: 12px; color: #5c7072; }
    .mtr-tag { position: absolute; left: 8px; top: 8px; font-size: 11.5px; font-weight: 700; background: rgba(255, 255, 255, 0.94); color: var(--zt-dark); border-radius: 6px; padding: 2px 8px; }
    .mtr-miss { aspect-ratio: 4 / 3; display: grid; place-items: center; border: 1px dashed #b5c6c7; border-radius: 12px; color: #5c7072; font-size: 12.5px; }
    .mtr-quote { background: #f5f9f9; border-radius: 12px; padding: 12px 16px; }
    .mtr-q { display: flex; justify-content: space-between; align-items: flex-start; gap: 14px; }
    .mtr-q p { margin: 4px 0 0; font-size: 14px; white-space: pre-line; overflow-wrap: anywhere; }
    .mtr-edit { flex: none; background: var(--zt-ink); border-color: var(--zt-ink); color: #fff; font-size: 12.5px; font-weight: 600; padding: 5px 14px; }
    .mtr-edit:hover, .mtr-edit:focus { background: var(--zt-ink); color: #fff; }
    @media (max-width: 900px) {
      .mtr-grid { grid-template-columns: minmax(0, 1fr); }
      .mtr-list { position: static; }
      .mtr-facts { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    }
  `,
})
export class MilestoneTrainings {
  readonly zed = input<readonly Row[]>([]);
  readonly zedPhotos = input<readonly MilestonePhoto[]>([]);
  readonly plan = input<readonly Row[]>([]);
  readonly planPhotos = input<readonly MilestonePhoto[]>([]);
  /** The page's milestone: the tab opens on the latest milestone with a training, else on it. */
  readonly milestone = input(1);
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** The page's remark editor and the training being edited (its Id), shown in place of the remark. */
  readonly editor = input<TemplateRef<unknown> | null>(null);
  readonly editingId = input<unknown>(null);
  readonly openImage = output<string>();
  readonly edit = output<Row>();

  protected readonly String = String;
  protected readonly str = str;
  private readonly pickedMilestone = signal<number | null>(null);
  protected readonly picked = signal<string | null>(null);

  protected readonly items = computed<TrainingItem[]>(() => {
    const named = (list: readonly MilestonePhoto[], name: string) => list.filter((p) => (p.name ?? '').includes(name));
    const zed = this.zed().map((row, i): TrainingItem => {
      const m = Number(row['NcCount']) || 1;
      const mine = this.zedPhotos().filter((p) => p.ncCount === m);
      const list = mine.length || this.zed().length > 1 ? mine : this.zedPhotos();
      return { key: 'zed-' + (str(row, 'Id') || i), kind: 'zed', row, milestone: m, role: 'lead', photos: named(list, 'Training Photo'), sheets: named(list, 'Attendance Sheet') };
    });
    const plan = this.plan().map((row, i): TrainingItem => {
      const m = Number(row['NcCount']) || 1;
      const list = this.planPhotos().filter((p) => (p.assessorId ?? '').trim() === str(row, 'AssessorId').trim() && p.ncCount === m);
      return {
        key: 'plan-' + (str(row, 'Id') || i), kind: 'plan', row, milestone: m, role: /^\s*co[-\s]?consultant/i.test(str(row, 'AssessorRank')) ? 'co' : 'lead',
        photos: named(list, 'Training Photo'), sheets: named(list, 'Attendance Sheet'),
      };
    });
    // The lead's first, then in the order they were held.
    plan.sort((a, b) => (a.role === b.role ? 0 : a.role === 'lead' ? -1 : 1));
    return [...zed, ...plan];
  });

  protected readonly milestones = computed(() => [...new Set([1, 2, 3, ...this.items().map((i) => i.milestone)])].sort((a, b) => a - b));

  protected countAt(n: number): number {
    return this.items().filter((i) => i.milestone === n).length;
  }

  protected readonly shownMilestone = computed(() => {
    const p = this.pickedMilestone();
    if (p !== null && this.countAt(p)) return p;
    const withTraining = this.milestones().filter((n) => this.countAt(n) && n <= Math.max(this.milestone(), 1));
    return withTraining[withTraining.length - 1] ?? this.milestones().find((n) => this.countAt(n)) ?? this.milestone();
  });

  protected readonly list = computed(() => this.items().filter((i) => i.milestone === this.shownMilestone()));
  protected readonly groups = computed(() =>
    (['zed', 'plan'] as const).map((kind) => ({ kind, items: this.list().filter((i) => i.kind === kind) })).filter((g) => g.items.length));
  protected readonly cur = computed(() => this.list().find((i) => i.key === this.picked()) ?? this.list()[0] ?? null);

  protected pickMilestone(n: number): void {
    this.pickedMilestone.set(n);
    this.picked.set(null);
  }

  protected roleText(role: 'lead' | 'co'): string {
    return role === 'co' ? t('staff.milestoneTrainings.co', 'Co-consultant') : t('staff.milestoneTrainings.lead', 'Lead consultant');
  }

  protected consultant(it: TrainingItem): string {
    return str(it.row, 'AssessorId');
  }

  protected val(r: Row, k: string): string {
    return str(r, k).trim() || '—';
  }

  /** 2026-12-15 (approved mock-up): "Recorded in app" short, as "05 Dec, 8:08 PM" (any form the app stored; else as it is). */
  protected recordedShort(r: Row): string {
    const v = str(r, 'CreatedDate').trim();
    const d = v ? new Date(v) : null;
    if (!d || Number.isNaN(d.getTime())) return v || '—';
    const h = d.getHours();
    return `${String(d.getDate()).padStart(2, '0')} ${MONTHS[d.getMonth()]}, ${h % 12 || 12}:${String(d.getMinutes()).padStart(2, '0')} ${h < 12 ? 'AM' : 'PM'}`;
  }

  /** The remark as written, without the app's "•" in front of each line. */
  protected remark(r: Row): string {
    return str(r, 'Remarks').replace(/^[ \t]*[•·][ \t]*/gm, '').trim() || '—';
  }

  /** "2026-12-01" as "01 Dec 2026"; anything else as it is. */
  protected heldDate(r: Row): string {
    const v = str(r, 'TrainingDate');
    const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v);
    return m ? `${m[3]} ${MONTHS[Number(m[2]) - 1]} ${m[1]}` : v || '—';
  }

  /** The list's line: "01 Dec, 4:05 PM". */
  protected heldShort(it: TrainingItem): string {
    const d = this.heldDate(it.row);
    const day = d === '—' ? '' : d.replace(/ \d{4}$/, '');
    return [day, str(it.row, 'TrainingTime')].filter(Boolean).join(', ') || '—';
  }
}
