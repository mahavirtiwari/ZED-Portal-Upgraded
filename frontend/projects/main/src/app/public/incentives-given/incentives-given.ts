import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { PublicLayout } from '../../msme/public-layout/public-layout';
import { CheckAnswer, CheckUnitForm } from './check-unit';
import { ADMIN_INCENTIVES_API, IncentivePage, IncentiveResult, IncentiveUnit, PUBLIC_INCENTIVES_API, count, incentiveName, incentivesText, pagesOf, rupees, unitsText } from './incentives-given.model';
import { UnitIncentivesDialog } from './unit-dialog';
import { UnitIncentivesView } from './unit-incentives';

interface Filters { q: string; level: string; incentive: string; state: string; district: string; size: string; year: string; gender: string }
const NO_FILTERS: Filters = { q: '', level: '', incentive: '', state: '', district: '', size: '', year: '', gender: '' };
type Sort = 'name' | 'amount' | 'date';

/**
 * 2027-01-02 (rule 101, approved design): the public page of the incentives given to ZED certified units, /incentives/submissions: one line for
 * each unit with its total reimbursed amount (the user: the split by level is only in the pop-up), boxes with the totals of each level, and a
 * check of one unit by its full number. Closed until the Admin opens it (Admin → Public website). With `preview` (the Admin's route) it shows
 * the saved choices while still closed. The old links' id (state), ct (level) and msmeSize are the filters at the start.
 */
@Component({
  selector: 'zed-incentives-given',
  imports: [PublicLayout, TextPipe, CheckUnitForm, UnitIncentivesDialog, UnitIncentivesView],
  templateUrl: './incentives-given.html',
  styleUrl: './incentives-given.scss',
})
export class IncentivesGivenPage {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly checkForm = viewChild(CheckUnitForm);

  /** Route data: the Admin's preview. */
  readonly preview = input(false);

  protected readonly api = computed(() => (this.preview() ? `${ADMIN_INCENTIVES_API}/preview` : PUBLIC_INCENTIVES_API));
  protected readonly info = signal<IncentivePage | null>(null);
  protected readonly result = signal<IncentiveResult | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  protected readonly filters = signal<Filters>(NO_FILTERS);
  protected readonly sort = signal<Sort>('name');
  /** The unit name as typed; searched on Search or Enter. */
  protected readonly text = signal('');
  /** The filters are open (phones). */
  protected readonly more = signal(false);
  /** The unit in the pop-up. */
  protected readonly open = signal<IncentiveUnit | null>(null);
  /** What "Check one unit" found; the list waits behind it. */
  protected readonly checked = signal<CheckAnswer | null>(null);
  protected readonly found = computed(() => { const c = this.checked(); return c && typeof c === 'object' ? c : null; });
  private per = 10;
  /** The newest question: an answer that comes after a newer question is left out. */
  private asked = 0;

  protected readonly closed = computed(() => this.info()?.open === false);
  protected readonly filtered = computed(() => Object.values(this.filters()).some((v) => v));
  protected readonly chosen = computed(() => { const f = this.filters(); return [f.incentive, f.state, f.district, f.size, f.year, f.gender].filter((v) => v).length; });
  /** The buttons take what is left of the last row of the filters (three in a row, the name takes two). */
  protected readonly goSpan = computed(() => 3 - (['state', 'district', 'size', 'date', 'gender'].filter((k) => this.shows(k)).length % 3));
  protected readonly districts = computed(() => this.info()?.states?.find((s) => s.code === this.filters().state)?.districts ?? []);
  protected readonly incentives = computed(() => (this.info()?.incentives ?? []).map((code) => ({ code, name: incentiveName(code) })).sort((a, b) => a.name.localeCompare(b.name)));
  protected readonly incentiveText = computed(() => (this.filters().incentive ? incentiveName(this.filters().incentive) : t('public.incentivesGiven.filter.allIncentives', 'All incentives')));
  protected readonly last = computed(() => Math.max(1, Math.ceil((this.result()?.total ?? 0) / (this.result()?.per ?? 10))));
  protected readonly pages = computed(() => pagesOf(this.result()?.page ?? 1, this.last()));
  protected readonly nameHead = computed(() =>
    this.shows('district') ? t('public.incentivesGiven.column.namePlace', 'Unit name and place')
      : this.shows('state') ? t('public.incentivesGiven.column.nameState', 'Unit name and state') : t('public.incentivesGiven.column.name', 'Unit name'));

  protected readonly number = count;
  protected readonly rupees = rupees;
  protected readonly units = unitsText;
  protected readonly given = incentivesText;

  constructor() {
    queueMicrotask(() => void this.load());
  }

  protected async load(): Promise<void> {
    this.failed.set(false);
    try {
      if (!this.info()) {
        const info = await firstValueFrom(this.http.get<IncentivePage>(`${this.api()}/page`));
        this.info.set(info);
        this.fromLink(info);
      }
      if (this.info()!.open) await this.read(this.result()?.page ?? 1);
    } catch {
      this.failed.set(true);
    }
  }

  /** The filters of an old link, as far as the page has them. */
  private fromLink(info: IncentivePage): void {
    const q = this.route.snapshot.queryParamMap;
    const same = (a: string, b: string | null) => a.toLowerCase() === (b ?? '').trim().toLowerCase();
    const level = (q.get('ct') ?? '').replace('-', '');
    this.filters.update((f) => ({
      ...f,
      state: info.states?.find((s) => same(s.code, q.get('id')?.replace(/^0+/, '') ?? null))?.code ?? '',
      size: info.sizes?.find((s) => same(s, q.get('msmeSize'))) ?? '',
      level: info.show?.includes('level') ? (['Bronze', 'Silver', 'Gold', 'ZEDX'].find((l) => same(l, level)) ?? '') : '',
    }));
  }

  protected shows(key: string): boolean {
    return !!this.info()?.show?.includes(key);
  }

  protected set(change: Partial<Filters>): void {
    this.filters.update((f) => ({ ...f, ...change, q: this.text().trim() }));
    this.toList();
    void this.read(1);
  }
  protected search(): void {
    this.set({});
  }
  protected clear(): void {
    this.text.set('');
    this.filters.set(NO_FILTERS);
    this.toList();
    void this.read(1);
  }
  protected setSort(sort: string): void {
    this.sort.set(sort as Sort);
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

  protected answer(a: CheckAnswer): void {
    this.checked.set(a);
    setTimeout(() => this.host.nativeElement.querySelector('.list')?.scrollIntoView?.({ block: 'nearest' }));
  }
  protected toList(): void {
    if (this.checked()) this.checkForm()?.reset();
    this.checked.set(null);
  }

  private async read(page: number): Promise<void> {
    const asked = ++this.asked;
    this.busy.set(true);
    this.failed.set(false);
    const params: Record<string, string | number> = { page, per: this.per };
    if (this.sort() !== 'name') params['sort'] = this.sort();
    for (const [k, v] of Object.entries(this.filters())) if (v) params[k] = v;
    try {
      const r = await firstValueFrom(this.http.get<IncentiveResult>(this.api(), { params }));
      if (asked === this.asked) this.result.set(r);
    } catch {
      if (asked === this.asked) this.failed.set(true);
    } finally {
      if (asked === this.asked) this.busy.set(false);
    }
  }

  protected first(r: IncentiveResult): number {
    return (r.page - 1) * r.per + 1;
  }
  protected count(n: number): string {
    if (!this.filtered()) return unitsText(n);
    return n === 1 ? t('public.incentivesGiven.count.oneFound', '1 unit found') : t('public.incentivesGiven.count.found', '{n} units found', { n: count(n) });
  }
}
