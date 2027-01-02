import { Component, OnInit, computed, inject, input, model, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { DashboardApi, RunningCase, RunningCases } from './dashboard.api';

/**
 * 2027-01-02 (the user on rule 110): what of a unit is still running on all three portals, in the dialogs that deactivate or block it. With a
 * running case (or one that could not be checked) a tick is needed; the API refuses it without, too.
 */
@Component({
  selector: 'zed-running-cases',
  imports: [DatePipe, TextPipe],
  template: `
    @if (!found()) {
      <p class="rc-note" role="status" data-checking>{{ 'Checking whether the unit has a running case ...' | t: 'staff.registeredMsme.disable.checking' }}</p>
    } @else if (needed()) {
      <div class="rc-box" role="alert" data-running>
        @if (found()!.cases.length) {
          <strong>{{ 'Please note: this unit has work in progress' | t: 'staff.registeredMsme.disable.runningTitle' }}</strong>
          <ul>
            @for (c of found()!.cases; track $index) {
              <li>{{ caseText(c) }}@if (c.since) { ({{ 'since {date}' | t: 'staff.registeredMsme.disable.since' : { date: (c.since | date: 'd MMM y') ?? '' } }}) }</li>
            }
          </ul>
        }
        @if (found()!.notChecked.length) {
          <p>{{ 'Could not be checked now: {modules}.' | t: 'staff.registeredMsme.disable.notChecked' : { modules: notChecked() } }}</p>
        }
        <p>{{ effect() }}</p>
        <label><input type="checkbox" id="confirmRunning" [checked]="answer() === true" (change)="tick($any($event.target).checked)" /><span>{{ 'I have checked this and want to go on all the same.' | t: 'staff.registeredMsme.disable.confirmRunning' }}</span></label>
      </div>
    }
  `,
  styles: `
    .rc-note { font-size: 13px; color: #5f7477; }
    .rc-box { margin-bottom: 16px; padding: 12px 14px; border: 1px solid #efd9a3; border-radius: 10px; background: #fff6df; color: #6b4700; font-size: 13px; }
    ul { margin: 8px 0; padding-left: 18px; }
    li + li { margin-top: 4px; }
    p { margin: 0; }
    label { display: flex; align-items: flex-start; gap: 8px; margin-top: 10px; font-weight: 600; }
    input { flex: none; margin-top: 3px; }
  `,
})
export class RunningCasesBox implements OnInit {
  private readonly api = inject(DashboardApi);

  readonly zedId = input.required<string>();
  /** What happens to the running work, in the dialog's own words. */
  readonly effect = input.required<string>();
  /** null: not read yet, or the tick is missing; false: nothing is running; true: ticked. */
  readonly answer = model<boolean | null>(null);

  protected readonly found = signal<RunningCases | null>(null);
  protected readonly needed = computed(() => !!this.found() && (this.found()!.cases.length > 0 || this.found()!.notChecked.length > 0));
  protected readonly notChecked = computed(() => (this.found()?.notChecked ?? []).map((m) => this.moduleName(m)).join(', '));

  async ngOnInit(): Promise<void> {
    let found: RunningCases;
    try {
      found = await firstValueFrom(this.api.running(this.zedId()));
    } catch {
      found = { cases: [], notChecked: ['Assessment', 'Handholding', 'Surveillance'] };
    }
    this.found.set(found);
    this.answer.set(this.needed() ? null : false);
  }

  protected tick(on: boolean): void {
    this.answer.set(on ? true : null);
  }

  /** "Handholding, Silver, Milestone 2: Consultants allotted". */
  protected caseText(c: RunningCase): string {
    const what = [this.moduleName(c.module), c.level,
      ...(c.milestone > 0 ? [t('staff.registeredMsme.disable.milestone', 'Milestone {no}', { no: c.milestone })] : [])].filter(Boolean).join(', ');
    return `${what}: ${c.status}`;
  }

  private moduleName(module: string): string {
    switch (module) {
      case 'Handholding': return t('staff.registeredMsme.disable.moduleHandholding', 'Handholding');
      case 'Surveillance': return t('staff.registeredMsme.disable.moduleSurveillance', 'Surveillance');
      default: return t('staff.registeredMsme.disable.moduleCertification', 'Certification');
    }
  }
}
