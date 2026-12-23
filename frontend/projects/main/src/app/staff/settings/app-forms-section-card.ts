import { Component, input, model, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import type { AppFormSection } from './app-forms';

/** "Milestones 1 and 3", "Milestone 1 only" or "Milestone 3 only": when a section or field of the handholding form is asked. */
export function askedAt(milestone: number | null | undefined): string {
  return milestone === 1 ? t('staff.appForms.milestone.one', 'Milestone 1 only')
    : milestone === 3 ? t('staff.appForms.milestone.three', 'Milestone 3 only') : t('staff.appForms.milestone.both', 'Milestones 1 and 3');
}

let nextId = 0;

/**
 * 2026-12-23 (approved design app-forms-sections-design.html): a section of the handholding form with its own switch, order and Edit;
 * the head opens its fields (projected).
 */
@Component({
  selector: 'zed-app-form-section-card',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    @let s = section();
    <article class="zed-card sec" [class.off]="!s.enabled" [class.open]="open()" [attr.data-section]="s.key">
      <div class="sh">
        <button type="button" class="hd" [attr.aria-expanded]="open()" [attr.aria-controls]="bodyId" (click)="open.set(!open())">
          <span class="no">{{ no() }}</span>
          <span><span class="nm">{{ s.label }} @if (s.custom) { <span class="chip add">{{ 'Added' | t: 'staff.appForms.row.chip.added' }}</span> }</span><small>{{ summary() }}</small></span>
        </button>
        <span class="chip" [class.m3]="s.milestone === 3" [class.m1]="s.milestone === 1">{{ asked(s.milestone) }}</span>
        <label class="af-switch" [class.off]="!s.enabled">
          <input type="checkbox" role="switch" [checked]="s.enabled" [disabled]="busy()" [attr.aria-label]="s.enabled ? ('Switch off {field}' | t: 'staff.appForms.row.switchOffAria' : { field: s.label }) : ('Switch on {field}' | t: 'staff.appForms.row.switchOnAria' : { field: s.label })" (click)="$event.preventDefault(); toggled.emit()" />
          <span class="af-track" aria-hidden="true"></span>{{ s.enabled ? ('On' | t: 'staff.appForms.row.onLabel') : ('Off' | t: 'staff.appForms.row.offLabel') }}
        </label>
        <div class="mv">
          <button type="button" class="btn btn-outline-primary btn-sm ic" [title]="'Move up' | t: 'staff.appForms.row.moveUpAria'" [attr.aria-label]="'Move up' | t: 'staff.appForms.row.moveUpAria'" [disabled]="first() || busy()" (click)="moved.emit(-1)">↑</button>
          <button type="button" class="btn btn-outline-primary btn-sm ic" [title]="'Move down' | t: 'staff.appForms.row.moveDownAria'" [attr.aria-label]="'Move down' | t: 'staff.appForms.row.moveDownAria'" [disabled]="last() || busy()" (click)="moved.emit(1)">↓</button>
          <button type="button" class="btn btn-outline-primary btn-sm" (click)="edited.emit()">{{ 'Edit' | t: 'staff.appForms.row.editButton' }}</button>
        </div>
        <button type="button" class="chev" tabindex="-1" aria-hidden="true" (click)="open.set(!open())"></button>
      </div>
      @if (!s.enabled) { <p class="offnote">{{ fields() === 1 ? ('Switched off. New cases are not asked this field.' | t: 'staff.appForms.section.offNoteOne') : ('Switched off. New cases are not asked these {count} fields.' | t: 'staff.appForms.section.offNote' : { count: fields() }) }}</p> }
      <div class="sb" [id]="bodyId" [hidden]="!open()">
        <ng-content />
        <button type="button" class="btn btn-outline-primary btn-sm mt-3" (click)="fieldAdded.emit()">{{ 'Add field to this section' | t: 'staff.appForms.section.addFieldButton' }}</button>
      </div>
    </article>
  `,
  styles: `
    .sec { padding: 0; margin-bottom: 12px; }
    .sec.off { background: #f8fafa; }
    .sh { display: grid; grid-template-columns: minmax(0, 1fr) 176px 72px auto 26px; gap: 14px; align-items: center; padding: 14px 20px; }
    .hd { display: flex; gap: 14px; align-items: center; min-width: 0; padding: 0; border: 0; background: none; text-align: left; color: inherit; cursor: pointer; }
    .hd:focus-visible { outline: 2px solid var(--zt-mid); outline-offset: 4px; border-radius: 6px; }
    .no { flex: none; display: grid; place-items: center; width: 30px; height: 30px; border-radius: 9px; background: var(--zt-tint-2); color: var(--zt-ink); font-weight: 700; font-size: 13px; }
    .nm { display: block; font-size: 16px; line-height: 1.35; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    small { display: block; font-size: 13px; color: #5f6f70; }
    .off :is(.no, .nm, small) { opacity: .62; }
    .chip { justify-self: start; padding: 3px 11px; border-radius: 20px; font-size: 12.5px; font-weight: 600; background: #eaf0f1; color: #41575a; white-space: nowrap; }
    .chip.m3 { background: #efe9fb; color: #55369a; }
    .chip.m1 { background: #fdf3e1; color: #6b4a10; }
    .chip.add { margin-left: 6px; background: #e2effc; color: #1c5fa0; vertical-align: 2px; }
    .af-switch { position: relative; white-space: nowrap; }
    .mv { display: flex; gap: 6px; }
    .mv .ic { width: 32px; padding-left: 0; padding-right: 0; font-weight: 700; }
    .chev { width: 26px; height: 32px; padding: 0; border: 0; background: none; cursor: pointer; }
    .chev::before { content: ''; display: block; width: 10px; height: 10px; margin: auto; border-right: 2px solid var(--zt-mid2, #2f7c83); border-bottom: 2px solid var(--zt-mid2, #2f7c83); transform: rotate(-45deg); transition: transform .15s; }
    .open .chev::before { transform: rotate(45deg); }
    .offnote { margin: 0 20px 14px 64px; padding: 8px 14px; border-radius: 9px; background: #fdf3e1; color: #6b4a10; font-size: 13px; }
    .sb { padding: 0 20px 20px; }
    @media (max-width: 860px) {
      .sh { grid-template-columns: minmax(0, 1fr) auto; gap: 10px 14px; padding: 14px 16px; }
      .chev { grid-area: 1 / 2; }
      .mv { justify-self: end; }
      .offnote { margin-left: 16px; margin-right: 16px; }
      .sb { padding: 0 16px 16px; }
    }`,
})
export class AppFormSectionCard {
  readonly section = input.required<AppFormSection>();
  readonly no = input.required<number>();
  readonly fields = input.required<number>();
  readonly summary = input('');
  readonly first = input(false);
  readonly last = input(false);
  readonly busy = input(false);
  readonly open = model(false);
  readonly toggled = output<void>();
  readonly moved = output<-1 | 1>();
  readonly edited = output<void>();
  readonly fieldAdded = output<void>();
  protected readonly bodyId = `zed-app-form-section-${++nextId}`;
  protected readonly asked = askedAt;
}
