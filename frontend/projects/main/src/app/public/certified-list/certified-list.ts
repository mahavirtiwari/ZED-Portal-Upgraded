import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PublicLayout } from '../../msme/public-layout/public-layout';
import { ADMIN_LIST_API, ListPage, ListResult, ListUnit, PUBLIC_LIST_API, pagesOf, placeOf, reasonOf, statusName } from './certified-list.model';
import { CertifiedUnitDialog } from './certified-unit';

interface Filters { q: string; level: string; state: string; district: string; sector: string; size: string; status: string }
const NO_FILTERS: Filters = { q: '', level: '', state: '', district: '', sector: '', size: '', status: '' };

/**
 * 2027-01-02 (rule 107, approved design): the public list of certified units, /certified-units: filters, a table, and a pop-up with what was
 * recorded at the visit. One page of units is loaded at a time. Closed until the Admin opens it (Admin → Public website), and linked from
 * nowhere until the ZED website is connected. With `preview` (the Admin's route) it shows the saved choices while still closed.
 */
@Component({
  selector: 'zed-certified-list',
  imports: [PublicLayout, TextPipe, CertifiedUnitDialog],
  templateUrl: './certified-list.html',
  styleUrl: './certified-list.scss',
})
export class CertifiedListPage {
  private readonly http = inject(HttpClient);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Route data: the Admin's preview. */
  readonly preview = input(false);

  protected readonly api = computed(() => (this.preview() ? `${ADMIN_LIST_API}/preview` : PUBLIC_LIST_API));
  protected readonly info = signal<ListPage | null>(null);
  protected readonly result = signal<ListResult | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected readonly filters = signal<Filters>(NO_FILTERS);
  /** The search text as typed; searched on Search or Enter. */
  protected readonly text = signal('');
  /** The filters are open (phones). */
  protected readonly more = signal(false);
  /** The unit in the pop-up. */
  protected readonly open = signal<ListUnit | null>(null);
  private per = 10;
  /** The newest question: an answer that comes after a newer question is left out. */
  private asked = 0;

  protected readonly closed = computed(() => this.info()?.open === false);
  protected readonly filtered = computed(() => Object.values(this.filters()).some((v) => v));
  protected readonly chosen = computed(() => [this.filters().state, this.filters().district, this.filters().sector, this.filters().size, this.filters().status].filter((v) => v).length);
  protected readonly districts = computed(() => this.info()?.states?.find((s) => s.code === this.filters().state)?.districts ?? []);
  protected readonly sectorName = computed(() => this.info()?.sectors?.find((s) => s.code === this.filters().sector)?.name ?? t('public.certifiedList.filter.allSectors', 'All sectors'));
  protected readonly last = computed(() => Math.max(1, Math.ceil((this.result()?.total ?? 0) / (this.result()?.per ?? 10))));
  protected readonly pages = computed(() => pagesOf(this.result()?.page ?? 1, this.last()));
  protected readonly nameHead = computed(() =>
    this.shows('address') ? t('public.certifiedList.column.nameAddress', 'Unit name and address')
      : this.shows('district') ? t('public.certifiedList.column.nameDistrict', 'Unit name, district and state')
        : this.shows('state') ? t('public.certifiedList.column.nameState', 'Unit name and state') : t('public.certifiedList.column.name', 'Unit name'));

  protected readonly status = statusName;
  protected readonly reason = reasonOf;
  protected readonly place = placeOf;

  constructor() {
    queueMicrotask(() => void this.load());
  }

  protected async load(): Promise<void> {
    this.failed.set(false);
    try {
      if (!this.info()) this.info.set(await firstValueFrom(this.http.get<ListPage>(`${this.api()}/page`)));
      if (this.info()!.open) await this.read(this.result()?.page ?? 1);
    } catch {
      this.failed.set(true);
    }
  }

  protected shows(key: string): boolean {
    return !!this.info()?.show?.includes(key);
  }

  protected set(change: Partial<Filters>): void {
    this.filters.update((f) => ({ ...f, ...change, q: this.text().trim() }));
    void this.read(1);
  }
  protected search(): void {
    this.set({});
  }
  protected clear(): void {
    this.text.set('');
    this.filters.set(NO_FILTERS);
    void this.read(1);
  }
  protected setPer(n: string): void {
    this.per = Number(n);
    void this.read(1);
  }
  protected async go(page: number): Promise<void> {
    await this.read(page);
    this.host.nativeElement.querySelector('.count')?.scrollIntoView?.({ block: 'center' });
  }

  private async read(page: number): Promise<void> {
    const asked = ++this.asked;
    this.busy.set(true);
    this.failed.set(false);
    const params: Record<string, string | number> = { page, per: this.per };
    for (const [k, v] of Object.entries(this.filters())) if (v) params[k] = v;
    try {
      const r = await firstValueFrom(this.http.get<ListResult>(this.api(), { params }));
      if (asked === this.asked) this.result.set(r);
    } catch {
      if (asked === this.asked) this.failed.set(true);
    } finally {
      if (asked === this.asked) this.busy.set(false);
    }
  }

  protected first(r: ListResult): number {
    return (r.page - 1) * r.per + 1;
  }
  protected number(n: number): string {
    return n.toLocaleString('en-IN');
  }
  protected count(n: number): string {
    const units = this.number(n);
    if (this.filtered()) return n === 1 ? t('public.certifiedList.count.oneFound', '1 unit found') : t('public.certifiedList.count.found', '{n} units found', { n: units });
    return n === 1 ? t('public.certifiedList.count.one', '1 unit') : t('public.certifiedList.count.all', '{n} units', { n: units });
  }
}
