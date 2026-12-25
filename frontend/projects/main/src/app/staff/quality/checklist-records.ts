import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { AuthService } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ChecklistRecord, SubmissionChecklistApi } from './quality.api';
import { TextPipe } from '../../content/page-text';

/**
 * 2026-11-17 (approved): the submission checklists ticked with an assessment's (milestone's) submissions, on its review pages:
 * one line per submission (who, as what, when), opened to the items as they were worded when ticked. Hidden when there is none
 * or the login may not see them. 2026-12-15 (the user, approved design): only on the Closing Meeting tab of every module's details
 * page (the desktop page, without one, on Parameters), as a "Submission confirmations" card: a timeline, newest first, each step
 * with what was confirmed, its stage, who and their role, when, and "N items ticked" opening the ticked items.
 */
@Component({
  selector: 'zed-checklist-records',
  imports: [DatePipe, TextPipe],
  template: `
    @if (records().length) {
      <section class="cr" data-checklist-records>
        <div class="cr-top">
          <span class="cr-ic" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M9 11l3 3 8-8" /><path d="M20 12v6a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h9" /></svg></span>
          <h3>{{ 'Submission confirmations' | t: 'staff.submissionChecklist.records.title' }}</h3>
          <small>{{ records().length === 1 ? ('{count} confirmation' | t: 'staff.submissionChecklist.records.one' : { count: 1 })
            : ('{count} confirmations' | t: 'staff.submissionChecklist.records.many' : { count: records().length }) }}</small>
        </div>
        <ol class="cr-tl">
          @for (r of records(); track r.id) {
            <li [attr.data-record]="r.id">
              <span class="cr-dot" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 12l5 5 9-10" /></svg></span>
              <div class="cr-ent" [class.on]="open() === r.id">
                <div class="cr-r1">
                  <b data-title>{{ r.title }}</b>
                  @if (r.stage) { <span class="cr-stage" [class.desk]="r.stage === 'Desktop'" data-stage>{{ r.stage }}</span> }
                  @if (r.at) { <span class="cr-when" data-at>{{ r.at | date: 'dd MMM yyyy, hh:mm a' }}</span> }
                </div>
                <div class="cr-r2">
                  @if (r.byName) { <span data-who>{{ r.byName }}</span> }
                  @if (r.role) { <span class="cr-role" data-role>{{ r.role }}</span> }
                  @if (r.items.length) {
                    <button type="button" class="btn btn-primary cr-tog" [attr.aria-expanded]="open() === r.id" (click)="open.set(open() === r.id ? null : r.id)">
                      {{ r.items.length === 1 ? ('{count} item ticked' | t: 'staff.submissionChecklist.records.itemTicked' : { count: 1 })
                        : ('{count} items ticked' | t: 'staff.submissionChecklist.records.itemsTicked' : { count: r.items.length }) }} {{ open() === r.id ? '▴' : '▾' }}</button>
                  }
                </div>
                @if (open() === r.id) {
                  <ul class="cr-items">@for (i of r.items; track $index) { <li><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12l5 5 9-10" /></svg>{{ i }}</li> }</ul>
                }
              </div>
            </li>
          }
        </ol>
      </section>
    }
  `,
  styles: `
    .cr { border: 1px solid #d9e2e3; border-radius: 14px; margin: 16px 0; background: #fff; overflow: hidden; }
    .cr-top { display: flex; align-items: center; gap: 12px; padding: 12px 18px; background: var(--zt-tint); border-bottom: 1px solid #d9e2e3; }
    .cr-top h3 { margin: 0; font-size: 17px; font-weight: 700; color: var(--zt-ink); }
    .cr-top small { margin-left: auto; font-size: 13px; color: #4a5a5b; }
    .cr-ic { width: 34px; height: 34px; border-radius: 10px; background: var(--zt-ink); display: inline-flex; align-items: center; justify-content: center; }
    svg { fill: none; stroke-linecap: round; stroke-linejoin: round; }
    .cr-ic svg { width: 18px; height: 18px; stroke: #fff; stroke-width: 2.2; }
    .cr-tl { list-style: none; margin: 0; padding: 16px 18px 2px; }
    .cr-tl > li { position: relative; padding: 0 0 14px 38px; }
    .cr-tl > li::before { content: ""; position: absolute; left: 11px; top: 26px; bottom: 0; width: 2px; background: #cfe0df; }
    .cr-tl > li:last-child::before { display: none; }
    .cr-dot { position: absolute; left: 0; top: 2px; width: 24px; height: 24px; border-radius: 50%; background: #2b7a2b; display: flex; align-items: center; justify-content: center; }
    .cr-dot svg { width: 13px; height: 13px; stroke: #fff; stroke-width: 3; }
    .cr-ent { border: 1px solid #e3eaea; border-radius: 12px; padding: 10px 14px; }
    .cr-ent.on { border-color: #9cc6c3; }
    .cr-r1, .cr-r2 { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
    .cr-r1 b { font-size: 14.5px; color: var(--zt-ink); }
    .cr-r2 { margin-top: 6px; font-size: 13.5px; color: var(--zt-ink); }
    .cr-stage { border-radius: 12px; padding: 2px 10px; font-size: 12px; font-weight: 700; background: var(--zt-tint); color: var(--zt-ink); }
    .cr-stage.desk { background: #efeafd; color: #4b2a8c; }
    .cr-when { margin-left: auto; font-size: 13px; color: #4a5a5b; white-space: nowrap; }
    .cr-role { border: 1px solid #c9d3d4; border-radius: 6px; padding: 1px 8px; font-size: 12px; color: #3d4f50; background: #f6f8f8; }
    .cr-tog { margin-left: auto; min-height: 32px; padding: 4px 12px; border-radius: 8px; font-size: 13px; font-weight: 700; white-space: nowrap; }
    .cr-items { list-style: none; margin: 10px 0 0; padding: 10px 0 0; border-top: 1px dashed #d9e2e3; display: grid; gap: 8px; }
    .cr-items li { display: flex; gap: 10px; font-size: 13.5px; color: #2b3b3c; line-height: 1.45; }
    .cr-items svg { flex: none; width: 18px; height: 18px; stroke: #2b7a2b; stroke-width: 2.6; }
  `,
})
export class ChecklistRecords {
  private readonly api = inject(SubmissionChecklistApi);
  private readonly auth = inject(AuthService);
  /** Master Admin, agency, assessor / consultant, Super Admin, Ministry: the logins the API answers. */
  private static readonly Roles = [7, 2, 3, 10, 8];

  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();
  /** Changed by the page after a submission so the new line shows. */
  readonly refresh = input(0);

  protected readonly records = signal<ChecklistRecord[]>([]);
  protected readonly open = signal<number | null>(null);
  /** There is something to show (2026-11-17: the details pages give the right rail its column only then). */
  readonly shown = computed(() => this.records().length > 0);

  constructor() {
    effect(() => {
      const z = this.zedId();
      const c = this.certification();
      this.refresh();
      if (z && c) untracked(() => void this.load(z, c));
    });
  }

  private async load(zedId: string, certification: string): Promise<void> {
    if (!ChecklistRecords.Roles.includes(this.auth.currentUser()?.roleId ?? 0)) return;
    try {
      this.records.set(await firstValueFrom(this.api.records(zedId, certification)));
    } catch {
      this.records.set([]);
    }
  }
}
