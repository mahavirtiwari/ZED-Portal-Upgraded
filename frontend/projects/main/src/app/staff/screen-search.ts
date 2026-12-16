import { Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { TextPipe } from '../content/page-text';
import { StaffMenuItem, menuGroupText, menuText } from './staff-menu';

/** How many screens the list under the box shows. */
const MAX_RESULTS = 8;

/**
 * 2026-12-08 (approved Admin menu regroup): "All settings" became this box at the right of the Admin's menu bar. Typing lists the
 * menu's screens whose name (or drop-down / heading) has the words; Enter or a click opens one; "All settings" opens the tiles page
 * (/staff/administration) with the words typed. Esc clears the box.
 */
@Component({
  selector: 'zed-screen-search',
  imports: [RouterLink, TextPipe],
  template: `
    <form class="ss-box" role="search" (submit)="$event.preventDefault(); go()">
      <svg class="ss-icon" viewBox="0 0 24 24" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="m20 20-3.5-3.5" /></svg>
      <input #box type="search" name="screen" class="ss-input" [placeholder]="'Find a screen' | t: 'staff.screenSearch.placeholder'"
             [attr.aria-label]="'Find a screen' | t: 'staff.screenSearch.placeholder'" autocomplete="off" spellcheck="false" maxlength="60"
             role="combobox" aria-controls="ss-list" [attr.aria-expanded]="open()"
             [value]="query()" (input)="query.set($any($event.target).value); open.set(true)" (focus)="open.set(true)"
             (keydown.escape)="clear()" (blur)="close()" />
    </form>
    @if (open() && query().trim()) {
      <ul class="ss-list" id="ss-list" role="listbox" (mousedown)="$event.preventDefault()">
        @for (r of results(); track r.item.label + r.item.route) {
          <li role="option">
            <a [routerLink]="r.item.route" [queryParams]="r.item.queryParams" (click)="clear()">
              <b>{{ menuText(r.item.label) }}</b><small>{{ r.where }}</small>
            </a>
          </li>
        } @empty {
          <li class="ss-empty">{{ 'No screen matches “{query}”.' | t: 'staff.screenSearch.empty' : { query: query().trim() } }}</li>
        }
        <li class="ss-all">
          <a routerLink="/staff/administration" [queryParams]="{ q: query().trim() }" (click)="clear()">{{ 'All settings' | t: 'staff.screenSearch.allLink' }} ›</a>
        </li>
      </ul>
    }
  `,
  styles: `
    :host { position: relative; display: inline-flex; }
    .ss-box { display: flex; align-items: center; gap: 7px; height: 32px; width: 196px; padding: 0 10px; border: 1px solid transparent;
      border-radius: 8px; background: rgba(0, 0, 0, 0.2); color: var(--zt-on-dark); }
    .ss-box:focus-within { border-color: rgba(255, 255, 255, 0.45); background: rgba(0, 0, 0, 0.28); }
    .ss-icon { flex: none; width: 15px; height: 15px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; }
    .ss-input { flex: 1; min-width: 0; height: 100%; padding: 0; border: 0; outline: none; background: transparent; color: #fff; font-size: 12px; font-weight: 500; }
    .ss-input::placeholder { color: var(--zt-on-dark); opacity: 1; }
    .ss-input::-webkit-search-cancel-button { display: none; }
    .ss-list { position: absolute; top: calc(100% + 6px); right: 0; z-index: 1050; width: 300px; margin: 0; padding: 6px; list-style: none;
      border-radius: 10px; background: #fff; box-shadow: 0 8px 24px rgba(16, 61, 64, 0.2); }
    .ss-list a { display: flex; flex-direction: column; gap: 1px; padding: 7px 10px; border-radius: 7px; color: #232527; text-decoration: none; }
    .ss-list a:hover, .ss-list a:focus { background: var(--zt-tint); }
    .ss-list b { font-size: 13px; font-weight: 600; overflow-wrap: anywhere; }
    .ss-list small { font-size: 11px; color: #5d7577; overflow-wrap: anywhere; }
    .ss-empty { padding: 7px 10px; font-size: 12.5px; color: #5d7577; }
    .ss-all { margin-top: 4px; padding-top: 4px; border-top: 1px solid #e3ecec; }
    .ss-all a { font-size: 12.5px; font-weight: 700; color: var(--zt-mid2, #2f7c83); }
    @media (max-width: 991.98px) {
      :host, .ss-box { width: 100%; }
      .ss-list { left: 0; right: auto; width: 100%; }
    }
  `,
})
export class ScreenSearch {
  /** The login's menu (the screens it can open). */
  readonly items = input.required<readonly StaffMenuItem[]>();
  private readonly router = inject(Router);
  private readonly box = viewChild.required<ElementRef<HTMLInputElement>>('box');
  protected readonly query = signal('');
  protected readonly open = signal(false);
  protected readonly menuText = menuText;

  /** The screens whose name, drop-down or heading has a word starting with each word typed; the name first. */
  protected readonly results = computed(() => {
    const words = this.query().trim().toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean);
    if (!words.length) return [];
    return this.items()
      .filter((i) => !!i.route && i.route !== '/staff/administration')
      .map((item) => {
        const name = menuText(item.label);
        const where = [menuGroupText(item.menu ?? item.group), item.menu ? menuGroupText(item.group) : ''].filter(Boolean).join(' › ');
        // Each word typed starts a word of the name or its place ("tat" is TAT, not "State").
        const has = (text: string) => { const parts = text.toLowerCase().split(/[^\p{L}\p{N}]+/u); return words.every((w) => parts.some((p) => p.startsWith(w))); };
        return { item, where, inName: has(name), ok: has(name + ' ' + where) };
      })
      .filter((r) => r.ok)
      .sort((a, b) => Number(b.inName) - Number(a.inName))
      .slice(0, MAX_RESULTS);
  });

  /** Enter: the first screen listed, or the tiles page with the words typed. */
  protected go(): void {
    const first = this.results()[0]?.item;
    const q = this.query().trim();
    if (!q) return;
    if (first?.route) void this.router.navigate([first.route], { queryParams: first.queryParams });
    else void this.router.navigate(['/staff/administration'], { queryParams: { q } });
    this.clear();
    this.box().nativeElement.blur();
  }

  protected clear(): void {
    this.query.set('');
    this.open.set(false);
  }

  protected close(): void {
    this.open.set(false);
  }
}
