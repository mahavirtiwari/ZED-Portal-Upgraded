import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { UnitIncentives } from './incentives-given.model';

/** The unit found, or why there is none: no incentive for the number, too many numbers tried, or the server not reached. */
export type CheckAnswer = UnitIncentives | 'none' | 'many' | 'failed';

/**
 * "Check one unit" (rule 101): banks and departments type the full Udyam or certificate number of a unit. The number is posted, never in the
 * address; the server allows a few a minute.
 */
@Component({
  selector: 'zed-check-unit',
  imports: [TextPipe],
  template: `
    <form class="chk" novalidate (submit)="$event.preventDefault(); check()">
      <h2>{{ 'Check one unit' | t: 'public.incentivesGiven.check.title' }}</h2>
      <p>{{ 'For banks and departments. Type the full number to see the incentives of that unit.' | t: 'public.incentivesGiven.check.text' }}</p>
      <label>{{ label() }}
        <input #box type="text" data-number maxlength="50" autocomplete="off" spellcheck="false" aria-describedby="ig-number-error" [attr.aria-invalid]="error() ? true : null" [value]="number()" (input)="number.set($any($event.target).value); error.set('')" /></label>
      <span class="err" id="ig-number-error" role="alert">{{ error() }}</span>
      <button type="submit" class="b" data-check [disabled]="busy()">{{ 'Check' | t: 'public.incentivesGiven.check.button' }}</button>
    </form>
  `,
  styles: `
    :host { display: block; }
    .chk { display: flex; flex-direction: column; gap: 12px; height: 100%; padding: 20px; border: 1px solid #d5e0e1; border-radius: 10px; background: #fff; box-shadow: 0 6px 20px rgb(16 50 54 / 10%); }
    h2 { margin: 0; font-size: 17px; font-weight: 700; color: var(--zt-ink, #174a4e); } p { margin: 0; color: #56676a; }
    label { display: flex; flex-direction: column; gap: 5px; margin: 0; font-size: 13px; font-weight: 600; color: var(--zt-ink, #174a4e); }
    input { width: 100%; max-width: none; height: 42px; padding: 0 12px; border: 1px solid #a9bfc1; border-radius: 6px; font-size: 15px; font-weight: 400; color: #2b3a3c; } input[aria-invalid] { border-color: #b3261e; }
    .err { font-size: 13px; font-weight: 600; color: #8c1a1a; } .err:empty { display: none; }
    .b { min-height: 42px; margin-top: auto; padding: 8px 18px; border: 0; border-radius: 6px; background: #2c4f54; color: #fff; font-size: 14px; font-weight: 600; } .b:hover { background: #1d393d; } .b:disabled { background: #e3e9ea; color: #5d6d70; }
    :is(input, button):focus-visible { outline: 3px solid #f0a92e; outline-offset: 2px; }
    @media (min-width: 701px) and (max-width: 1199.98px) { .chk { display: grid; grid-template-columns: minmax(0, 1fr) 140px; align-items: end; gap: 10px 14px; } h2, p, .err { grid-column: 1 / -1; } .err { grid-row: 4; } .b { margin: 0; } }
    @media (max-width: 700px) { .chk { padding: 16px; } }
  `,
})
export class CheckUnitForm {
  private readonly http = inject(HttpClient);
  private readonly box = viewChild.required<ElementRef<HTMLInputElement>>('box');

  readonly api = input.required<string>();
  /** The numbers the Admin allows. */
  readonly udyam = input(true);
  readonly certificate = input(true);
  readonly answered = output<CheckAnswer>();

  protected readonly number = signal('');
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly label = computed(() =>
    this.udyam() && this.certificate() ? t('public.incentivesGiven.check.both', 'Udyam number or ZED certificate number')
      : this.udyam() ? t('public.incentivesGiven.check.udyam', 'Udyam number') : t('public.incentivesGiven.check.certificate', 'ZED certificate number'));

  /** The list is shown again. */
  reset(): void {
    this.number.set('');
    this.error.set('');
  }

  protected async check(): Promise<void> {
    if (this.busy()) return;
    const number = this.number().replace(/\s+/g, '').toUpperCase();
    // As PublicIncentiveList.FullNumber, so that a part of a number does not use up one of the tries.
    const full = number.startsWith('UDYAM') ? this.udyam() && /^UDYAM-[A-Z]{2}-\d{2}-\d{7}$/.test(number) : this.certificate() && /^(?=.*\d)[A-Z0-9_/-]{8,50}$/.test(number);
    if (!full) return this.refuse(number ? this.notFull() : t('public.incentivesGiven.check.empty', 'Type a number.'));
    this.busy.set(true);
    try {
      this.answered.emit(await firstValueFrom(this.http.post<UnitIncentives>(`${this.api()}/check`, { number })));
    } catch (err) {
      const status = err instanceof HttpErrorResponse ? err.status : 0;
      if (status === 400) this.refuse(this.notFull());
      else this.answered.emit(status === 404 ? 'none' : status === 429 ? 'many' : 'failed');
    } finally {
      this.busy.set(false);
    }
  }

  private notFull(): string {
    return t('public.incentivesGiven.check.notFull', 'Type the full number.');
  }
  private refuse(why: string): void {
    this.error.set(why);
    this.box().nativeElement.focus();
  }
}
