import { Component, computed, inject, input } from '@angular/core';
import { TextPipe } from '../../content/page-text';
import { LinkageService } from './linkage.api';

/**
 * 2026-12-05 (people / organisation linkage): a name of an assessor, consultant, agency, consultant organisation or unit on a staff
 * page. For the Master Admin and its operation admins with the agencies screen it is a link-styled button that opens the
 * linkage side panel (History-style drawer); for every other login it is the plain text it was before. Inside the panel it opens the
 * next step of the same panel (Back returns). Bold by default, as the lists showed the names.
 */
/** A list cell (lists hand over loose records) as trimmed text. */
function cell(v: unknown): string {
  return v === null || v === undefined ? '' : String(v).trim();
}

@Component({
  selector: 'zed-person-link',
  imports: [TextPipe],
  host: { class: 'zpl' },
  template: `
    @if (canOpen()) {
      <button type="button" class="zpl-btn" [class.plain]="!bold()" [attr.data-link-id]="id()"
              [title]="'Show who this is and their links' | t: 'staff.linkage.link.tooltip'"
              (click)="openIt($event)">{{ label() }}</button>
    } @else if (bold()) {
      <b>{{ label() }}</b>
    } @else {
      {{ label() }}
    }
  `,
  styles: `
    :host { display: inline; }
    .zpl-btn { display: inline; padding: 0; border: 0; background: none; color: var(--zt-dark); font: inherit; font-weight: 700; text-align: left;
      text-decoration: underline; text-decoration-color: rgba(31, 111, 120, 0.35); text-underline-offset: 2px; cursor: pointer; overflow-wrap: break-word; }
    .zpl-btn.plain { font-weight: inherit; }
    .zpl-btn:hover, .zpl-btn:focus-visible { color: var(--zt-ink); text-decoration-color: currentColor; }
  `,
})
export class PersonLink {
  /** A login ID (Users.UserId) or, with kind 'msme', a ZED ID. */
  readonly id = input<unknown>('');
  readonly name = input<unknown>('');
  readonly kind = input<'user' | 'msme'>('user');
  readonly bold = input(true);
  /** Inside the panel: the next step of the chain, not a new one. */
  readonly chain = input(false);

  private readonly linkage = inject(LinkageService);
  private readonly key = computed(() => cell(this.id()));
  protected readonly label = computed(() => cell(this.name()) || this.key());
  protected readonly canOpen = computed(() => this.linkage.canUse() && !!this.key());

  protected openIt(event: Event): void {
    event.stopPropagation();
    const id = this.key();
    const target = { kind: this.kind(), id, name: this.label() } as const;
    if (this.chain()) this.linkage.open(target);
    else this.linkage.start(target);
  }
}
