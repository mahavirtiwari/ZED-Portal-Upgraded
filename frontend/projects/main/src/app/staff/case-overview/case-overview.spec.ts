import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { CaseCard, CaseChip, CaseHeader, CaseSummary, briefDate, coords, mapLink, placeCells, stepState } from './case-overview';
import { TrackerStep } from '../../msme/shared/step-tracker';

@Component({
  imports: [CaseHeader, CaseSummary],
  template: `
    <zed-case-header [crumbs]="[{ label: 'Home', link: '/staff' }, { label: 'ZEDMSME000005' }]" title="Pump Engineers · Silver" [chips]="chips()"
      [steps]="steps()" [current]="current()" label="Stage of the assessment">
      <button type="button" class="btn btn-primary back">Back</button>
    </zed-case-header>
    <zed-case-summary [cards]="cards()" />
  `,
})
class Host {
  readonly chips = signal<CaseChip[]>([
    { label: 'ZEDMSME000005', key: 'zed-id' },
    { label: 'Desktop', tone: 'info', key: 'mode' },
    { label: 'NC 1 open', tone: 'warn', key: 'result' },
  ]);
  readonly steps = signal<TrackerStep[]>([
    { label: 'Documents submitted', note: '18 Nov 2026' },
    { label: 'Allotted', note: '19 Nov 2026' },
    { label: 'NCs closed', note: '0 of 1' },
    { label: 'Verified', note: null },
    { label: 'Certified', note: null },
  ]);
  readonly current = signal(2);
  readonly cards = signal<CaseCard[]>([
    {
      title: 'Unit', icon: 'unit', key: 'unit', cells: [
        { label: 'Unit name', value: 'Pump Engineers', key: 'unit-name' },
        { label: 'Level', value: 'Silver', strong: true, key: 'level' },
        { label: 'Udyam registration', value: '', key: 'udyam' },
        { label: 'Same PAN units', samePan: 'ZEDMSME000005', key: 'same-pan' },
        { label: 'Unit address', value: 'Plot 1, Guntur', wide: true, key: 'address', map: { coords: coords('26.44', '80.32'), url: mapLink('26.44', '80.32') } },
      ],
    },
    {
      title: 'Assessment', icon: 'assessment', key: 'assessment', cells: [
        { label: 'Assessment agency', value: 'Agency One', sub: 'AGENCY1', key: 'agency' },
        { label: 'Desktop assessor', value: 'Assessor One', sub: 'DA1', key: 'assessor' },
        { label: 'Mode', value: 'Desktop', key: 'mode' },
        { label: 'Result', value: 'NC 1 open', chip: 'warn', key: 'result' },
        { label: 'Surveillance number', value: '2', key: 'extra' },
        { label: 'Completed', value: 'Not yet', wide: true, key: 'completed' },
      ],
    },
  ]);
}

describe('Case overview (2026-12-02, approved redesign of every case details page)', () => {
  let el: HTMLElement;
  let http: HttpTestingController;
  let fixture: ReturnType<typeof TestBed.createComponent<Host>>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Host],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(Host);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    await fixture.whenStable();
    http.expectOne('/api/staff/msme-profile/ZEDMSME000005/same-pan').flush({
      pan: 'ABCDE1234F', this: null,
      others: [{ zedId: 'ZEDMSME000006', unitName: 'Pump Two', address: 'Plot 2', status: 'Bronze · Certified' }, { zedId: 'ZEDMSME000007', unitName: 'Pump Three', address: 'Plot 3', status: 'Silver · In progress' }],
    });
    await fixture.whenStable();
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  describe('header card', () => {
    it('shows the breadcrumb, the title, the chips under it and the page buttons on the right', () => {
      const head = el.querySelector('zed-case-header')!;
      expect(head.classList).toContain('zc-head');
      expect([...head.querySelectorAll('.zc-crumb a, .zc-crumb span:not(.zc-sep)')].map((c) => c.textContent!.trim())).toEqual(['Home', 'ZEDMSME000005']);
      expect(head.querySelector('h2.zc-title')!.textContent!.trim()).toBe('Pump Engineers · Silver');
      const chips = [...head.querySelectorAll('.zc-chips .zc-chip')];
      expect(chips.map((c) => c.textContent!.trim())).toEqual(['ZEDMSME000005', 'Desktop', 'NC 1 open']);
      expect(chips[0].classList).toContain('plain');
      expect(chips[2].classList).toContain('warn');
      expect(head.querySelector('.zc-actions button.back')).not.toBeNull();
    });

    it('puts the status bar inside the card, under the top line, as one centred line of steps', () => {
      const head = el.querySelector('zed-case-header')!;
      const status = head.querySelector('.zc-status')!;
      // Under the head row, in the same card (the separate stepper card is gone).
      expect(status.previousElementSibling!.classList).toContain('zc-head-top');
      const list = status.querySelector('ol.zc-steps')!;
      expect(list.getAttribute('aria-label')).toBe('Stage of the assessment');
      expect(list.children.length).toBe(5);
      expect(status.children.length).toBe(1);
    });

    it('marks the steps done (tick), current (its number, aria-current) and later (number), each with its short date', () => {
      const steps = [...el.querySelectorAll('.zc-step')];
      expect(steps.map((s) => s.className.match(/zc-(done|now|next)/)![1])).toEqual(['done', 'done', 'now', 'next', 'next']);
      expect(steps[0].querySelector('.zc-dot svg')).not.toBeNull();
      expect(steps[2].querySelector('.zc-dot')!.textContent!.trim()).toBe('3');
      expect(steps[2].getAttribute('aria-current')).toBe('step');
      expect(steps[3].getAttribute('aria-current')).toBeNull();
      expect(steps[4].querySelector('.zc-dot')!.textContent!.trim()).toBe('5');
      expect(steps.map((s) => s.querySelector('.zc-name')!.textContent!.trim())).toEqual(['Documents submitted', 'Allotted', 'NCs closed', 'Verified', 'Certified']);
      expect(steps[0].querySelector('.zc-date')!.textContent!.trim()).toMatch(/^18 Nov( 2026)?$/);
      expect(steps[2].querySelector('.zc-date')!.textContent!.trim()).toBe('0 of 1');
      expect(steps[3].querySelector('.zc-date')).toBeNull();
    });
  });

  describe('summary cards', () => {
    it('shows two cards, each with an icon tile and its title', () => {
      const cards = [...el.querySelectorAll('zed-case-summary .zc-card')];
      expect(cards.length).toBe(2);
      expect(cards.map((c) => c.querySelector('.zc-card-head .zc-card-title')!.textContent!.trim())).toEqual(['Unit', 'Assessment']);
      expect(cards.every((c) => !!c.querySelector('.zc-card-head .zc-ico svg'))).toBe(true);
    });

    it('puts each card on its own full-width row, cells four to a row, rows padded so the separators line up (2026-12-02)', () => {
      const cards = [...el.querySelectorAll('zed-case-summary .zc-card')];
      const order = (card: Element) => [...card.querySelectorAll('.zc-grid > .zc-cell')].map((c) => c.getAttribute('data-cell') ?? 'filler');
      // Unit: the four facts, then the address on its own row.
      expect(order(cards[0])).toEqual(['unit-name', 'level', 'udyam', 'same-pan', 'address']);
      expect(el.querySelector('[data-cell="address"]')!.classList).toContain('zc-wide');
      // Assessment: four, then the extra cell and three empty cells before the wide row, so every row is whole.
      expect(order(cards[1])).toEqual(['agency', 'assessor', 'mode', 'result', 'extra', 'filler', 'filler', 'filler', 'completed']);
      expect(cards[1].querySelectorAll('.zc-filler[aria-hidden="true"]').length).toBe(3);
      // The cards stand one under the other (the summary is one column).
      expect(cards[0].nextElementSibling).toBe(cards[1]);
    });

    it('shows each label above its value: bold level, ID under the name, result as a chip, a dash when empty', () => {
      const cell = (k: string) => el.querySelector(`[data-cell="${k}"]`)!;
      expect(cell('level').querySelector('dt')!.textContent!.trim()).toBe('Level');
      expect(cell('level').querySelector('dd .zc-strong')!.textContent!.trim()).toBe('Silver');
      expect(cell('agency').querySelector('.zc-sub')!.textContent!.trim()).toBe('AGENCY1');
      expect(cell('agency').querySelector('dd')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Agency One AGENCY1');
      expect(cell('result').querySelector('.zc-chip.warn')!.textContent!.trim()).toBe('NC 1 open');
      expect(cell('udyam').querySelector('dd')!.textContent!.trim()).toBe('—');
      expect(cell('address').querySelector('.zc-coords')!.textContent!.trim()).toBe('26.44, 80.32');
      const map = cell('address').querySelector<HTMLAnchorElement>('a.zc-map-link')!;
      expect(map.textContent!.trim()).toBe('Open map');
      expect(map.getAttribute('href')).toBe('https://www.google.com/maps?q=26.44,80.32');
    });

    it('shows the same PAN units as a chip that opens the side panel', async () => {
      const chip = el.querySelector<HTMLButtonElement>('[data-cell="same-pan"] button.spc-chip')!;
      expect(chip.textContent!.replace(/\s+/g, ' ').trim()).toBe('2 units›');
      expect(el.querySelector('zed-same-pan-drawer')).toBeNull();
      chip.click();
      fixture.detectChanges();
      await fixture.whenStable();
      expect(el.querySelector('zed-same-pan-drawer')).not.toBeNull();
    });
  });
});

describe('Case overview helpers', () => {
  it('pads each run of cells to whole rows of four, a wide cell on a row of its own', () => {
    const placed = placeCells([{ label: 'a' }, { label: 'b' }, { label: 'c' }, { label: 'w', wide: true }, { label: 'd' }, { label: 'e' }, { label: 'f' }, { label: 'g' }, { label: 'h' }]);
    expect(placed.map((p) => (p.filler ? '·' : p.label)).join('')).toBe('abc·wdefgh···');
    expect(placeCells([{ label: 'a' }, { label: 'b' }, { label: 'c' }, { label: 'd' }]).some((p) => p.filler)).toBe(false);
    expect(placeCells([{ label: 'a' }], 2).map((p) => !!p.filler)).toEqual([false, true]);
    // Two to a row (tablet) a filler with no real cell beside it would make an empty row: it is marked to hide there.
    expect(placeCells([{ label: 'a' }, { label: 'b' }]).map((p) => !!p.tabletEmpty)).toEqual([false, false, true, true]);
    expect(placeCells([{ label: 'a' }]).map((p) => !!p.tabletEmpty)).toEqual([false, false, true, true]);
    expect(placeCells([{ label: 'a' }, { label: 'b' }, { label: 'c' }]).map((p) => !!p.tabletEmpty)).toEqual([false, false, false, false]);
  });

  it('shortens dates of the current year on the status line and keeps other notes', () => {
    const today = new Date(2026, 11, 2);
    expect(briefDate('18 Nov 2026', today)).toBe('18 Nov');
    expect(briefDate('03 Jan 2025', today)).toBe('3 Jan 2025');
    expect(briefDate('Completed 14 Nov 2026', today)).toBe('Completed 14 Nov');
    expect(briefDate('2 of 3', today)).toBe('2 of 3');
    expect(briefDate(null, today)).toBe('');
  });

  it('gives each step its state from the current step', () => {
    expect([0, 1, 2].map((i) => stepState(i, 1))).toEqual(['done', 'now', 'next']);
    expect([0, 1, 2].map((i) => stepState(i, 3))).toEqual(['done', 'done', 'done']);
  });

  it('formats coordinates and their map link', () => {
    expect(coords('', '')).toBe('');
    expect(coords('26.4', '')).toBe('26.4, —');
    expect(mapLink('26.4', '80.3')).toBe('https://www.google.com/maps?q=26.4,80.3');
    expect(mapLink('', '80.3')).toBe('');
    expect(mapLink('x', '80.3')).toBe('');
  });
});
