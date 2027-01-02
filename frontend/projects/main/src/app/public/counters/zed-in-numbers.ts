import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, inject, input, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { NgTemplateOutlet } from '@angular/common';
import { PublicLayout } from '../../msme/public-layout/public-layout';
import { TextPipe, t } from '../../content/page-text';
import { CounterMap } from './counter-map';
import { CounterStates } from './counter-states';
import { ADMIN_COUNTERS_API, CounterView, CountersResponse, LEVEL_KEYS, PUBLIC_COUNTERS_API, shown, viewOf } from './counters.model';

const MEDALS: Record<string, { dark: string; mid: string; light: string; letter: string }> = {
  bronze: { dark: '#8f4f22', mid: '#c98a5b', light: '#f7e6da', letter: 'B' },
  silver: { dark: '#59656f', mid: '#a6b1ba', light: '#edf1f4', letter: 'S' },
  gold: { dark: '#8a6300', mid: '#dcae2c', light: '#fdf3cf', letter: 'G' },
  zedx: { dark: '#163a61', mid: '#5c90c6', light: '#e3edf7', letter: 'Z-X' },
};
/** The medal's toothed edge. */
const MEDAL_EDGE = Array.from({ length: 32 }, (_, i) => {
  const a = (Math.PI * i) / 16;
  const r = i % 2 ? 28 : 31.5;
  return `${(32 + r * Math.sin(a)).toFixed(1)},${(32 - r * Math.cos(a)).toFixed(1)}`;
}).join(' ');

/**
 * 2027-01-02 (rule 108, approved design): the public counters, /zed-in-numbers. MSMEs registered and pledged, the subsidy and benefits
 * provided, and the units certified at each level; each with its Manufacturing and Services numbers, and on a click state by state on the
 * map of India and in the table. No sign-in and no unit's detail. Closed until the Admin opens it (Admin → Public website), and linked
 * from nowhere until the ZED website is connected. With `preview` (the Admin's route) it shows the saved choices while still closed.
 */
@Component({
  selector: 'zed-in-numbers',
  imports: [PublicLayout, TextPipe, CounterMap, CounterStates, NgTemplateOutlet],
  templateUrl: './zed-in-numbers.html',
  styleUrl: './zed-in-numbers.scss',
})
export class ZedInNumbersPage {
  private readonly http = inject(HttpClient);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  /** Route data: the Admin's preview. */
  readonly preview = input(false);

  protected readonly medals = MEDALS;
  protected readonly edge = MEDAL_EDGE;
  protected readonly data = signal<CountersResponse | null>(null);
  protected readonly failed = signal(false);
  private readonly chosen = signal('registered');
  protected readonly state = signal('');

  protected readonly counters = computed(() => (this.data()?.counters ?? []).map(viewOf));
  /** The benefits, highest first; shown only while their counter is. */
  protected readonly benefits = computed(() => (this.data()?.benefits ?? []).map(viewOf).sort((a, b) => b.total - a.total));
  protected readonly closed = computed(() => !!this.data() && (!this.data()!.open || !this.all().length));
  protected readonly registered = computed(() => this.counters().find((c) => c.key === 'registered'));
  /** Not shown when the Admin hides every benefit. */
  protected readonly money = computed(() => (this.benefits().length ? this.counters().find((c) => c.key === 'benefits') : undefined));
  protected readonly levels = computed(() => this.counters().filter((c) => LEVEL_KEYS.includes(c.key)));
  private readonly all = computed(() => [this.registered(), this.money(), ...this.levels(), ...this.benefits()].filter((c): c is CounterView => !!c));
  /** The counter on the map: the chosen one, else the first the Admin shows. */
  protected readonly current = computed(() => this.all().find((c) => c.key === this.chosen()) ?? this.all()[0]);
  protected readonly withStates = computed(() => !!this.current()?.rows.length);
  /** Some units have neither type on record. */
  protected readonly untyped = computed(() => this.all().some((c) => c.manufacturing !== null && c.manufacturing + c.services! < c.total));
  protected readonly updated = computed(() => {
    const at = this.data()?.at;
    if (!at) return '';
    const d = new Date(at);
    return d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) + ', ' + d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
  });

  constructor() {
    queueMicrotask(() => void this.load());
  }

  protected async load(): Promise<void> {
    this.failed.set(false);
    this.data.set(null);
    try {
      this.data.set(await firstValueFrom(this.http.get<CountersResponse>(this.preview() ? `${ADMIN_COUNTERS_API}/preview` : PUBLIC_COUNTERS_API)));
    } catch {
      this.failed.set(true);
    }
  }

  protected text(v: CounterView, n: number): string {
    return shown(v, n);
  }

  /** A level's name without "certified", which the small cards leave out. */
  protected levelName(key: string): string {
    switch (key) {
      case 'bronze': return t('public.counters.level.bronze', 'Bronze');
      case 'silver': return t('public.counters.level.silver', 'Silver');
      case 'gold': return t('public.counters.level.gold', 'Gold');
      default: return t('public.counters.level.zedx', 'ZED-X');
    }
  }

  protected width(v: CounterView): number {
    const top = this.benefits()[0]?.total ?? 0;
    return top ? (v.total / top) * 100 : 0;
  }

  protected choose(key: string): void {
    this.chosen.set(key);
    this.state.set('');
    // The map comes into view when the click was away from it (phones, the benefits below).
    const map = this.host.nativeElement.querySelector<HTMLElement>('zed-counter-map');
    if (!map?.scrollIntoView) return;
    const top = map.getBoundingClientRect().top;
    if (top < 0 || top > window.innerHeight * 0.45)
      map.scrollIntoView({ behavior: window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'start' });
  }

  protected chooseState(code: string): void {
    this.state.update((s) => (s === code ? '' : code));
  }
}
