import { HttpClient } from '@angular/common/http';
import { AfterViewInit, Component, ElementRef, OnDestroy, inject, input, output, signal, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { TextPipe } from '../../content/page-text';
import { IncentiveUnit, UnitIncentives } from './incentives-given.model';
import { UnitIncentivesView } from './unit-incentives';

/** The pop-up of a unit of the list (rule 101). */
@Component({
  selector: 'zed-unit-incentives-dialog',
  imports: [TextPipe, UnitIncentivesView],
  template: `
    <dialog #dialog aria-labelledby="ig-name" (close)="closed.emit()" (click)="$event.target === dialog && close()">
      <div class="dh"><div><h2 id="ig-name">{{ unit().name }}</h2>@if (unit().place; as p) { <p>{{ p }}</p> }</div>
        <button type="button" class="x" [attr.aria-label]="'Close' | t: 'public.incentivesGiven.unit.closeButton'" (click)="close()">×</button></div>
      <div class="db" tabindex="-1" [attr.aria-busy]="!detail() && !failed()">
        @if (failed()) {
          <div class="fail"><b>{{ 'The details could not be opened' | t: 'public.incentivesGiven.unit.failed.title' }}</b><p>{{ 'Please check your internet connection and try again.' | t: 'public.incentivesGiven.failed.text' }}</p>
            <button type="button" class="b" data-again (click)="load()">{{ 'Try again' | t: 'public.incentivesGiven.failed.button' }}</button></div>
        } @else if (detail(); as d) {
          <zed-unit-incentives [unit]="d" [show]="show()" />
        } @else {
          <p class="visually-hidden" role="status">{{ 'Loading the details…' | t: 'public.incentivesGiven.unit.loading' }}</p>
          <div class="sk" style="height: 62px"></div><div class="sk" style="width: 30%"></div><div class="sk" style="height: 200px"></div>
        }
      </div>
    </dialog>
  `,
  styles: `
    dialog { width: min(1000px, calc(100vw - 48px)); max-width: none; max-height: min(880px, calc(100dvh - 48px)); margin: auto; padding: 0; border: 0; border-radius: 12px; overflow: hidden; color: #2b3a3c; box-shadow: 0 24px 70px rgb(10 32 35 / 42%); }
    dialog[open] { display: flex; flex-direction: column; } dialog::backdrop { background: rgb(12 32 35 / 62%); }
    .dh { flex: none; display: flex; align-items: flex-start; justify-content: space-between; gap: 20px; padding: 20px 20px 20px 28px; background: var(--zt-ink, #174a4e); }
    .dh h2 { margin: 0; font-size: 23px; font-weight: 700; line-height: 1.3; color: #fff; overflow-wrap: anywhere; } .dh p { margin: 3px 0 0; font-size: 15px; color: #d3e6e8; }
    .x { flex: none; width: 38px; height: 38px; border: 1px solid rgb(255 255 255 / 45%); border-radius: 6px; background: transparent; color: #fff; font-size: 22px; line-height: 1; } .x:hover { background: rgb(255 255 255 / 16%); }
    .db { flex: 1; min-height: 0; overflow: auto; overscroll-behavior: contain; outline: 0; padding: 24px 28px 28px; }
    button:focus-visible { outline: 3px solid #f0a92e; outline-offset: 2px; }
    .fail { padding: 24px 0; text-align: center; } .fail p { margin: 4px 0 14px; } .b { min-height: 42px; padding: 8px 18px; border: 0; border-radius: 6px; background: #2c4f54; color: #fff; font-weight: 600; } .b:hover { background: #1d393d; }
    .sk { height: 18px; margin-bottom: 20px; border-radius: 6px; background: #e3ebec; animation: pulse 1.2s ease-in-out infinite alternate; } @keyframes pulse { to { opacity: .45; } }
    @media (max-width: 700px) { dialog { width: 100vw; height: 100dvh; max-height: none; margin: 0; border-radius: 0; } .dh { gap: 12px; padding: 16px; } .dh h2 { font-size: 19px; } .dh p { font-size: 14px; } .db { padding: 16px 16px 28px; } }
    @media (prefers-reduced-motion: reduce) { .sk { animation: none; } }
  `,
})
export class UnitIncentivesDialog implements AfterViewInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  readonly unit = input.required<IncentiveUnit>();
  readonly api = input.required<string>();
  readonly show = input.required<string[]>();
  readonly closed = output<void>();

  protected readonly detail = signal<UnitIncentives | null>(null);
  protected readonly failed = signal(false);

  ngAfterViewInit(): void {
    this.dialog().nativeElement.showModal?.();
    document.body.style.overflow = 'hidden';
    queueMicrotask(() => void this.load());
  }
  ngOnDestroy(): void {
    document.body.style.overflow = '';
  }

  protected close(): void {
    const d = this.dialog().nativeElement;
    // The dialog's own close event tells the list.
    if (d.close) d.close();
    else this.closed.emit();
  }

  protected async load(): Promise<void> {
    this.failed.set(false);
    try {
      this.detail.set(await firstValueFrom(this.http.get<UnitIncentives>(`${this.api()}/${this.unit().id}`)));
    } catch {
      this.failed.set(true);
    }
  }
}
