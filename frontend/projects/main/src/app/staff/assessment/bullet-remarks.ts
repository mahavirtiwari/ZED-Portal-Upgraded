import { Component, ElementRef, computed, effect, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';

const BULLET = '• ';

/** The points of remarks stored one per line (an old paragraph is one point); a typed "•" or "-" in front is dropped. */
export function remarkPoints(text: string | null | undefined): string[] {
  return (text ?? '').replace(/\r\n?/g, '\n').split('\n').map((l) => l.trim().replace(/^[•\-*]\s*/, '').trim()).filter(Boolean);
}

/** The points as the text box shows them, each with its "•". */
export function pointsText(text: string | null | undefined): string {
  return remarkPoints(text).map((p) => BULLET + p).join('\n');
}

/** What was typed, every line with its "•" ('' stays empty). */
export function bulletText(text: string): string {
  return text.split('\n').map((l) => (l.startsWith(BULLET) || l === '•' ? l : BULLET + l.replace(/^[•\-*]\s*/, ''))).join('\n');
}

/** Enter in the text box: the next point; the box's new text. */
export function nextPoint(e: Event): string {
  e.preventDefault();
  const el = e.target as HTMLTextAreaElement;
  const at = el.selectionStart ?? el.value.length;
  const text = el.value.slice(0, at) + '\n' + BULLET + el.value.slice(el.selectionEnd ?? at);
  el.value = text;
  el.selectionStart = el.selectionEnd = at + 1 + BULLET.length;
  return text;
}

/**
 * 2026-12-02 (the user: "Make assessor comment in web as mandatory and in bullets"): the assessor's remarks on a requirement as
 * a list of points. Editing is a textarea whose lines carry a "•" (Enter starts the next point); empty lines are dropped and at
 * least one point is needed (the server checks the same: RequirementRemarks). "Remarks required" shows while a decided
 * requirement has none. Read-only: the points as a list.
 */
@Component({
  selector: 'zed-bullet-remarks',
  imports: [FormsModule, TextPipe],
  host: { class: 'd-block' },
  template: `
    @if (editing()) {
      <div class="brm-edit">
        <textarea #box [ngModel]="draft()" (ngModelChange)="onInput($event)" (keydown.enter)="newPoint($event)" maxlength="2400"
          [attr.aria-label]="'Assessor remarks, one point per line' | t: 'staff.bulletRemarks.aria'"></textarea>
        <div class="brm-bar">
          <button type="button" class="btn btn-primary btn-sm" data-save-remarks [disabled]="busy() || !draftPoints().length" (click)="saveIt()">{{ 'Save remarks' | t: 'staff.bulletRemarks.saveButton' }}</button>
          <button type="button" class="btn btn-default btn-sm" [disabled]="busy()" (click)="editing.set(false)">{{ 'Cancel' | t: 'staff.bulletRemarks.cancelButton' }}</button>
          <span class="brm-hint">{{ 'One point per line; press Enter for the next point.' | t: 'staff.bulletRemarks.hint' }}</span>
        </div>
        @if (error()) { <span class="brm-err">{{ error() }}</span> }
      </div>
    } @else {
      @if (points().length) {
        <ul class="brm-list" data-remark-points>@for (p of points(); track $index) { <li>{{ p }}</li> }</ul>
      } @else if (!required()) { <span class="zp-muted">—</span> }
      @if (required() && !points().length) { <span class="brm-need" data-remarks-required>{{ 'Remarks required' | t: 'staff.bulletRemarks.required' }}</span> }
      @if (editable()) {
        <div class="brm-bar">
          <button type="button" class="btn btn-sm zp-btn" data-edit-remarks [disabled]="busy()" (click)="start()">{{ points().length ? ('Edit remarks' | t: 'staff.bulletRemarks.editButton') : ('Add remarks' | t: 'staff.bulletRemarks.addButton') }}</button>
        </div>
      }
    }
  `,
})
export class BulletRemarks {
  readonly value = input<string | null>(null);
  readonly editable = input(false);
  /** Show "Remarks required" while there are none (a decided requirement). */
  readonly required = input(false);
  readonly busy = input(false);
  readonly save = output<string>();

  protected readonly editing = signal(false);
  protected readonly draft = signal('');
  protected readonly error = signal('');
  protected readonly points = computed(() => remarkPoints(this.value()));
  protected readonly draftPoints = computed(() => remarkPoints(this.draft()));
  private readonly box = viewChild<ElementRef<HTMLTextAreaElement>>('box');

  constructor() {
    // The editor takes the cursor when it opens, at the end of the last point.
    effect(() => {
      const el = this.box()?.nativeElement;
      if (!el) return;
      el.focus();
      el.selectionStart = el.selectionEnd = el.value.length;
    });
  }

  protected start(): void {
    const pts = this.points();
    this.draft.set((pts.length ? pts : ['']).map((p) => BULLET + p).join('\n'));
    this.error.set('');
    this.editing.set(true);
  }

  /** Every line keeps its "•" while typing. */
  protected onInput(text: string): void {
    this.draft.set(bulletText(text));
  }

  protected newPoint(e: Event): void {
    this.draft.set(nextPoint(e));
  }

  protected saveIt(): void {
    const pts = this.draftPoints();
    if (!pts.length) return this.error.set(t('staff.bulletRemarks.emptyError', 'Please enter at least one remark.'));
    if (pts.some((p) => p.length > 500)) return this.error.set(t('staff.bulletRemarks.longError', 'A remark can be up to 500 characters.'));
    this.save.emit(pts.join('\n'));
    this.editing.set(false);
  }
}
