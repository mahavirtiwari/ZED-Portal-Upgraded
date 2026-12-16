import { Component, HostListener, inject } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { LinkageService } from './linkage.api';
import { PORTAL_SYSTEM } from '../../portal-system';

/**
 * 2026-12-05 (people / organisation linkage): "Find anyone" in the staff header, beside Search ZED ID, for the Master Admin and its
 * operation admins with the agencies screen. It opens the linkage side panel on its search box (name, ID, e-mail, mobile or PAN of
 * assessors, consultants, agencies, consultant organisations and MSMEs). Ctrl+Shift+F (⌘⇧F) opens it from anywhere. Drawn like the
 * Search ZED ID box, as a button so the menu row keeps its room.
 */
@Component({
  selector: 'zed-find-anyone',
  imports: [TextPipe],
  template: `
    <button type="button" class="fa-box" (click)="open()" [title]="consultancy ? ('Find consultants, consultant organisations and MSMEs (Ctrl Shift F)' | t: 'staff.findAnyone.consultancy.tooltip') : ('Find assessors, consultants, organisations and MSMEs (Ctrl Shift F)' | t: 'staff.findAnyone.tooltip')">
      <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="9" cy="8" r="4" /><path d="M2 21v-1a6 6 0 0 1 9.5-4.9" /><circle cx="17" cy="16" r="3.2" /><path d="m22 21-2.6-2.6" /></svg>
      <span>{{ 'Find anyone' | t: 'staff.findAnyone.button' }}</span>
    </button>
  `,
  styles: `
    :host { display: inline-flex; }
    .fa-box { display: flex; align-items: center; gap: 7px; height: 32px; padding: 0 10px; border: 1px solid transparent; border-radius: 8px;
      background: rgba(0, 0, 0, 0.2); color: var(--zt-tint); font-size: 12px; font-weight: 600; white-space: nowrap; }
    .fa-box:hover, .fa-box:focus-visible { border-color: rgba(255, 255, 255, 0.45); background: rgba(0, 0, 0, 0.28); color: #fff; }
    svg { flex: none; width: 16px; height: 16px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    @media (max-width: 991.98px) {
      :host, .fa-box { width: 100%; }
    }
  `,
})
export class FindAnyone {
  private readonly linkage = inject(LinkageService);
  /** 2026-12-11 (Consultancy Master Admin audit): the handholding portal has no assessors. */
  protected readonly consultancy = PORTAL_SYSTEM === 'consultancy';

  protected open(): void {
    this.linkage.start({ kind: 'search', text: '' });
  }

  @HostListener('document:keydown', ['$event'])
  protected shortcut(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && event.shiftKey && !event.altKey && event.key.toLowerCase() === 'f') {
      event.preventDefault();
      this.open();
    }
  }
}
