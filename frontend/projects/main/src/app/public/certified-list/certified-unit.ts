import { HttpClient } from '@angular/common/http';
import { AfterViewInit, Component, ElementRef, OnDestroy, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { Amount, ListUnit, UnitDetail, amountOf, dayOf, placeOf } from './certified-list.model';

interface Fact { key: string; name: string; value: string; wide?: boolean }

/** The pop-up of a unit of the public list (rule 107): its certificate, its products one at a time with their picture, and the other details. */
@Component({
  selector: 'zed-certified-unit',
  imports: [TextPipe],
  template: `
    <dialog #dialog aria-labelledby="cu-name" (close)="closed.emit()" (click)="$event.target === dialog && close()">
      <div class="dh"><div><h2 id="cu-name">{{ unit().name }}</h2>@if (place(unit()); as a) { <p>{{ a }}</p> }</div>
        <button type="button" class="x" [attr.aria-label]="'Close' | t: 'public.certifiedList.unit.closeButton'" (click)="close()">×</button></div>
      <div class="db" tabindex="-1" [attr.aria-busy]="!detail() && !failed()">
        @if (failed()) {
          <div class="note center"><b>{{ 'The details could not be opened' | t: 'public.certifiedList.unit.failed.title' }}</b>{{ 'Please check your internet connection and try again.' | t: 'public.certifiedList.failed.text' }}
            <div><button type="button" class="b" data-again (click)="load()">{{ 'Try again' | t: 'public.certifiedList.failed.button' }}</button></div></div>
        } @else if (detail(); as d) {
          <dl class="facts">@for (f of top(); track f.key) { <div [class.w]="f.wide" [attr.data-k]="f.key"><dt>{{ f.name }}</dt><dd>{{ f.value }}</dd></div> }</dl>
          @if (note(); as n) { <div class="note" data-note><b>{{ n.title }}</b>{{ n.text }}</div> }
          @if (product(); as p) {
            <h3>{{ 'Products' | t: 'public.certifiedList.unit.products' }}</h3>
            <p class="by">{{ recorded() }}</p>
            <div class="pv" [class.one]="d.products!.length === 1">
              @if (d.products!.length > 1) {
                <div class="pl">@for (x of d.products; track x.no) { <button type="button" class="pn" [attr.data-product]="x.no" [attr.aria-pressed]="x.no === p.no" (click)="chosen.set(x.no)">{{ x.name }}</button> }</div>
              }
              <div class="pd" aria-live="polite" [class.pic]="p.picture && !broken().includes(p.no)">
                @if (p.picture && !broken().includes(p.no)) {
                  @for (no of [p.no]; track no) { <img [src]="api() + '/' + d.id + '/pictures/' + no" [alt]="'Picture of {name}' | t: 'public.certifiedList.unit.pictureAlt' : { name: p.name }" (error)="broken.set([...broken(), no])" /> }
                }
                <div><h4>{{ p.name }}</h4><dl class="rows">@for (f of rows(); track f.key) { <div [attr.data-k]="f.key"><dt>{{ f.name }}</dt><dd>{{ f.value }}</dd></div> }</dl></div>
              </div>
            </div>
          }
          @if (together().length) {
            <h3>{{ 'All products together' | t: 'public.certifiedList.unit.together' }}</h3>
            <dl class="facts" data-together>@for (f of together(); track f.key) { <div [attr.data-k]="f.key"><dt>{{ f.name }}</dt><dd>{{ f.value }}</dd></div> }</dl>
          }
          @if (other().length) {
            <h3>{{ 'Other details' | t: 'public.certifiedList.unit.other' }}</h3>
            <dl class="facts" data-other>@for (f of other(); track f.key) { <div [attr.data-k]="f.key"><dt>{{ f.name }}</dt><dd>{{ f.value }}</dd></div> }</dl>
          }
        } @else {
          <p class="visually-hidden" role="status">{{ 'Loading the details…' | t: 'public.certifiedList.unit.loading' }}</p>
          <div class="sk" style="height: 62px"></div><div class="sk" style="width: 30%"></div><div class="sk" style="height: 240px"></div>
        }
      </div>
    </dialog>
  `,
  styleUrl: './certified-unit.scss',
})
export class CertifiedUnitDialog implements AfterViewInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');

  readonly unit = input.required<ListUnit>();
  readonly api = input.required<string>();
  /** The details the Admin shows. */
  readonly show = input.required<string[]>();
  readonly closed = output<void>();

  protected readonly detail = signal<UnitDetail | null>(null);
  protected readonly failed = signal(false);
  protected readonly chosen = signal(0);
  /** Products whose picture could not be loaded. */
  protected readonly broken = signal<number[]>([]);
  protected readonly place = placeOf;

  protected readonly product = computed(() => this.detail()?.products?.find((p) => p.no === this.chosen()) ?? this.detail()?.products?.[0]);

  protected readonly top = computed<Fact[]>(() => {
    const d = this.detail()!;
    return this.facts([
      ['level', t('public.certifiedList.unit.level', 'Certification level'), d.level],
      ['from', t('public.certifiedList.unit.certifiedOn', 'Certified on'), d.certifiedOn && dayOf(d.certifiedOn)],
      ['to', t('public.certifiedList.unit.validUpto', 'Valid up to'), d.validUpto && dayOf(d.validUpto)],
      ['size', t('public.certifiedList.unit.size', 'Size'), d.size],
      ['sector', t('public.certifiedList.unit.sector', 'NIC sector'), d.sector],
    ]).map((f) => ({ ...f, wide: f.key === 'sector' }));
  });
  protected readonly rows = computed<Fact[]>(() => {
    const p = this.product()!;
    return this.facts([['exp', t('public.certifiedList.unit.exported', 'Exported'), p.exported], ...this.made(p)]);
  });
  protected readonly together = computed<Fact[]>(() => (this.detail()!.together ? this.facts(this.made(this.detail()!.together!)) : []));
  protected readonly other = computed<Fact[]>(() => {
    const d = this.detail()!;
    return this.facts([
      ['energy', t('public.certifiedList.unit.energy', 'Energy used'), d.energy],
      ['raw', t('public.certifiedList.unit.raw', 'Raw material imported'), d.rawImported],
      ['out', t('public.certifiedList.unit.outside', 'Work given outside'), d.outside],
    ]);
  });
  /** Why there are no products; nothing when the Admin hides all of it. */
  protected readonly note = computed(() => {
    const d = this.detail()!;
    if (d.source === 'none')
      return ['prod', 'energy', 'raw', 'out'].some((k) => this.show().includes(k)) ? {
        title: t('public.certifiedList.unit.noVisit.title', 'No visit at this level'),
        text: t('public.certifiedList.unit.noVisit.text', 'This certificate was given after checking documents online, so there are no visit details to show.'),
      } : null;
    return d.products && !d.products.length ? {
      title: t('public.certifiedList.unit.noProducts.title', 'Product details are not available'),
      text: t('public.certifiedList.unit.noProducts.text', 'They were not recorded when this unit was certified.'),
    } : null;
  });
  protected readonly recorded = computed(() => {
    const d = this.detail()!;
    const date = d.visitOn ? dayOf(d.visitOn) : '';
    const by = d.source === 'own' ? t('public.certifiedList.unit.by.own', 'Given by the unit in its application.')
      : d.source === 'remote' ? date ? t('public.certifiedList.unit.by.remoteOn', 'Recorded at the remote assessment on {date}.', { date }) : t('public.certifiedList.unit.by.remote', 'Recorded at the remote assessment.')
        : date ? t('public.certifiedList.unit.by.onsiteOn', 'Recorded at the onsite visit on {date}.', { date }) : t('public.certifiedList.unit.by.onsite', 'Recorded at the onsite visit.');
    if (d.products!.length < 2) return by;
    return by + ' ' + (d.products!.some((p) => p.picture) ? t('public.certifiedList.unit.clickPicture', 'Click a product name to see its picture and details.')
      : t('public.certifiedList.unit.click', 'Click a product name to see its details.'));
  });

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
      this.detail.set(await firstValueFrom(this.http.get<UnitDetail>(`${this.api()}/${this.unit().id}`)));
    } catch {
      this.failed.set(true);
    }
  }

  private made(p: { capacity: Amount | null; used: Amount | null; india: string | null; abroad: string | null }): [string, string, string | null][] {
    return [
      ['cap', t('public.certifiedList.unit.capacity', 'Capacity in a month'), p.capacity && amountOf(p.capacity)],
      ['use', t('public.certifiedList.unit.used', 'Used in a month'), p.used && amountOf(p.used)],
      ['dom', t('public.certifiedList.unit.india', 'Customers in India'), p.india],
      ['intl', t('public.certifiedList.unit.abroad', 'Customers in other countries'), p.abroad === '' ? t('public.certifiedList.unit.none', 'None') : p.abroad],
    ];
  }
  private facts(list: [string, string, string | null][]): Fact[] {
    return list.filter((f) => f[2]).map(([key, name, value]) => ({ key, name, value: value! }));
  }
}
