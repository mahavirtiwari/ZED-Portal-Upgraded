import { Component, ElementRef, afterRenderEffect, input, output, viewChild } from '@angular/core';
import { TextPipe } from '../../content/page-text';

export type AlertKind = 'error' | 'success';

/** What the dialog shows; the title defaults to the legacy "Error!" / "Success!". */
export interface AlertMessage {
  kind: AlertKind;
  text: string;
  title?: string;
}

export const errorAlert = (text: string): AlertMessage => ({ kind: 'error', text });
export const successAlert = (text: string): AlertMessage => ({ kind: 'success', text });

let nextId = 0;

/**
 * Modal message in the style of the legacy pages' `swal("Error!", text, "error")` and
 * `swal("Success!", text, "success")` (SweetAlert 2.x look: icon, title, text, OK). Shown wherever the
 * page is scrolled. OK, Escape or a click outside closes it; the page clears its message on `closed`.
 * Focus goes to OK while open and back to where it was on close.
 *
 *   <zed-alert-dialog [message]="alert()" (closed)="alert.set(null)" />
 */
@Component({
  selector: 'zed-alert-dialog',
  imports: [TextPipe],
  template: `
    @if (message(); as m) {
      <div class="swal-overlay" (click)="close()" (keydown)="onKey($event)">
        <div class="swal-modal" role="dialog" aria-modal="true" [attr.aria-labelledby]="id + '-title'" [attr.aria-describedby]="id + '-text'" (click)="$event.stopPropagation()">
          @if (m.kind === 'error') {
            <div class="swal-icon swal-icon--error" aria-hidden="true">
              <span class="swal-icon--error__line swal-icon--error__line--left"></span>
              <span class="swal-icon--error__line swal-icon--error__line--right"></span>
            </div>
          } @else {
            <div class="swal-icon swal-icon--success" aria-hidden="true">
              <span class="swal-icon--success__line swal-icon--success__line--long"></span>
              <span class="swal-icon--success__line swal-icon--success__line--tip"></span>
            </div>
          }
          <div class="swal-title" [id]="id + '-title'">{{ m.title ?? (m.kind === 'error' ? ('Error!' | t: 'common.alert.errorTitle') : ('Success!' | t: 'common.alert.successTitle')) }}</div>
          <div class="swal-text" [id]="id + '-text'">{{ m.text }}</div>
          <div class="swal-footer"><button #ok type="button" class="swal-button" (click)="close()">{{ 'OK' | t: 'common.alert.okButton' }}</button></div>
        </div>
      </div>
    }
  `,
  // 2026-12-10 (the owner: 'enhance the UI of applicant login all pop-ups'): the applicant pop-ups' look (16px card, dark
  // teal title and OK, light foot, soft icon circles) instead of the SweetAlert blue.
  styles: `
    .swal-overlay { position: fixed; inset: 0; z-index: 10000; display: flex; align-items: center; justify-content: center; overflow-y: auto; background: rgb(15 35 38 / 55%); backdrop-filter: blur(2px); }
    .swal-modal { width: 440px; max-width: calc(100% - 32px); margin: 16px auto; padding: 8px 0 0; background: #fff; border-radius: 16px; text-align: center; box-shadow: 0 24px 60px rgb(15 35 38 / 28%); overflow: hidden; }
    .swal-icon { position: relative; box-sizing: content-box; width: 80px; height: 80px; margin: 20px auto 12px; border: 4px solid; border-radius: 50%; transform: scale(.8); }
    .swal-icon--error { border-color: #e0786e; background: #fdf1ef; }
    .swal-icon--error__line { position: absolute; top: 37px; display: block; width: 47px; height: 5px; border-radius: 2px; background: #b0362b; }
    .swal-icon--error__line--left { left: 17px; transform: rotate(45deg); }
    .swal-icon--error__line--right { right: 16px; transform: rotate(-45deg); }
    .swal-icon--success { border-color: #bfdcd8; background: var(--zt-tint-2); }
    .swal-icon--success__line { position: absolute; display: block; height: 5px; border-radius: 2px; background: var(--zt-dark); }
    .swal-icon--success__line--long { top: 38px; right: 8px; width: 47px; transform: rotate(-45deg); }
    .swal-icon--success__line--tip { top: 46px; left: 14px; width: 25px; transform: rotate(45deg); }
    .swal-title { padding: 0 20px; margin-bottom: 8px; font-size: 20px; font-weight: 700; color: var(--zt-ink); }
    .swal-text { display: block; padding: 0 24px; font-size: 14.5px; line-height: 1.55; color: #3a4b4d; text-align: center; overflow-wrap: break-word; white-space: pre-line; }
    .swal-footer { margin-top: 20px; padding: 14px 20px; background: #f6f9f9; border-top: 1px solid #e3ebeb; text-align: center; }
    .swal-button { min-width: 120px; padding: 10px 28px; border: none; border-radius: 9px; background: var(--zb-main, #1f5c61); color: #fff; font-size: 14px; font-weight: 700; cursor: pointer; }
    .swal-button:hover { background: var(--zb-main-hover, #184a4e); }
    .swal-button:focus-visible { outline: none; box-shadow: 0 0 0 3px rgb(31 92 97 / 30%); }
  `,
  host: { '(document:keydown.escape)': 'escape($event)' },
})
export class AlertDialog {
  readonly message = input<AlertMessage | null>(null);
  readonly closed = output<void>();

  protected readonly id = `zed-alert-${nextId++}`;
  private readonly ok = viewChild<ElementRef<HTMLButtonElement>>('ok');
  private opener: HTMLElement | null = null;
  private open = false;

  constructor() {
    afterRenderEffect(() => {
      const isOpen = !!this.message();
      const ok = this.ok()?.nativeElement;
      if (isOpen && !this.open) this.opener = document.activeElement as HTMLElement | null;
      if (isOpen) ok?.focus();
      else if (this.open) this.opener?.focus?.();
      this.open = isOpen;
    });
  }

  protected close(): void {
    this.closed.emit();
  }

  protected escape(event: Event): void {
    if (!this.message()) return;
    event.preventDefault();
    this.close();
  }

  /** OK is the only control: Tab keeps focus on it. */
  protected onKey(event: KeyboardEvent): void {
    if (event.key !== 'Tab') return;
    event.preventDefault();
    this.ok()?.nativeElement.focus();
  }
}
