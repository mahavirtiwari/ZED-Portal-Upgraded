import { Component, DestroyRef, computed, inject, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { DatesPipe } from '../date-text';
import { RemoteApi, RemoteStart, Selfie } from './remote.api';

/** How often the page asks again whether the assessment was started and the unit's details have arrived. */
export const UNIT_CHECK_SECONDS = 20;

/**
 * 2026-12-29 (the user, old-versus-new rule 33): the "Start Assessment" step of a remote assessment. The lead assessor starts it
 * before answering anything, and Proceed opens for the unit in the ZED MSME app; the co-assessor sees that it waits for the lead.
 * After it, the page shows whether the unit's details (name, selfie, site photo: the Admin's Remote Assessment form) have
 * arrived, and asks for them again by itself until they have.
 */
@Component({
  selector: 'zed-remote-start',
  imports: [TextPipe, DatesPipe],
  template: `
    <div class="start-card" id="remoteStart" role="status" [attr.data-started]="start().started">
      @if (!start().started) {
        <div class="words">
          @if (canStart()) {
            <strong>{{ 'Start the assessment before you answer anything.' | t: 'staff.remote.start.heading' }}</strong>
            <span>{{ 'The unit can then proceed in the ZED MSME app and send its details. It is told by e-mail.' | t: 'staff.remote.start.text' }}</span>
          } @else {
            <strong>{{ 'The assessment is not started yet.' | t: 'staff.remote.start.waiting.heading' }}</strong>
            <span>{{ 'The lead assessor starts it. The unit cannot proceed in the ZED MSME app until then.' | t: 'staff.remote.start.waiting.text' }}</span>
          }
          @if (date()) { <span class="on">{{ 'Assessment date: {date}' | t: 'staff.remote.start.date.label' : { date: (date() | dates) } }}</span> }
        </div>
        @if (canStart()) {
          <button type="button" class="btn btn-dark start-assessment" [disabled]="busy() || locked()" (click)="started.emit()">{{ 'Start Assessment' | t: 'staff.remote.start.button' }}</button>
        }
      } @else {
        <div class="words">
          <strong>{{ heading() }}</strong>
          @if (start().details.length) {
            <ul class="arrivals">
              @for (d of start().details; track d.key) {
                <li [class.in]="d.received" [attr.data-detail]="d.key">
                  <span class="what">{{ d.label }}</span>
                  <span class="chip">{{ d.received ? ('Received' | t: 'staff.remote.start.received') : ('Not yet' | t: 'staff.remote.start.notYet') }}</span>
                </li>
              }
            </ul>
          }
        </div>
      }
    </div>
  `,
  styles: `
    .start-card { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 16px; background: #fff; border: 1px solid #dfe9ea; border-radius: 10px;
      padding: 12px 14px; margin-bottom: 14px; font-size: 14px; color: #23474a; }
    .words { flex: 1 1 260px; display: flex; flex-direction: column; gap: 4px; min-width: 0; overflow-wrap: anywhere; }
    .start-assessment { font-weight: 700; }
    .arrivals { list-style: none; margin: 4px 0 0; padding: 0; display: flex; flex-wrap: wrap; gap: 8px 20px; }
    .arrivals li { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 8px; }
    .chip { font-size: 12px; font-weight: 600; border-radius: 999px; padding: 2px 10px; background: #fff4dc; color: #7a4f00; }
    .in .chip { background: #e2f4e8; color: #17603a; }
  `,
})
export class RemoteStartCard {
  private readonly api = inject(RemoteApi);

  readonly start = input.required<RemoteStart>();
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();
  /** The viewer is the lead assessor of the open assessment. */
  readonly canStart = input.required<boolean>();
  readonly busy = input(false);
  /** Another window edits the case: this one is read-only (it still shows what has arrived). */
  readonly locked = input(false);
  /** The agreed assessment date, as the page has it. */
  readonly date = input<unknown>('');
  /** "Start Assessment" was pressed. */
  readonly started = output<void>();
  /** The start or the unit's details changed since the page was read. */
  readonly arrived = output<{ start: RemoteStart; selfies: Selfie[] }>();

  protected readonly complete = computed(() => this.start().started && this.start().details.every((d) => d.received));
  protected readonly heading = computed(() => {
    if (!this.start().details.length) return t('staff.remote.start.done.heading', 'The assessment is started.');
    return this.complete()
      ? t('staff.remote.start.arrived.heading', "The assessment is started. The unit's details have arrived.")
      : t('staff.remote.start.waitUnit.heading', "The assessment is started. Waiting for the unit's details from the ZED MSME app.");
  });

  private asking = false;

  constructor() {
    const timer = setInterval(() => this.check(), UNIT_CHECK_SECONDS * 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** Asks again, on a page the assessor is looking at, until everything has arrived; a failed try is left to the next one. */
  private check(): void {
    if (this.asking || this.busy() || this.complete() || document.visibilityState === 'hidden') return;
    this.asking = true;
    this.api.unit(this.zedId(), this.certification()).subscribe({
      next: (r) => {
        this.asking = false;
        if (r.start && JSON.stringify(r.start) !== JSON.stringify(this.start())) this.arrived.emit({ start: r.start, selfies: r.selfies });
      },
      error: () => (this.asking = false),
    });
  }
}
