import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { CaseCard, CaseCell, CaseChip, CaseHeader, CaseSummary, briefDate, coords, distanceM, distanceText, factRows, headFacts, mapLink, placeCells, stepState, titleParts } from './case-overview';
import { TrackerStep } from '../../msme/shared/step-tracker';

@Component({
  imports: [CaseHeader, CaseSummary],
  template: `
    <zed-case-header [crumbs]="[{ label: 'Home', link: '/staff' }, { label: 'ZEDMSME000005' }]" title="Pump Engineers · Silver" [chips]="chips()"
      [steps]="steps()" [current]="current()" [facts]="facts()" label="Stage of the assessment">
      <button type="button" class="btn btn-primary back">Back</button>
    </zed-case-header>
    <zed-case-summary [cards]="cards()" [steps]="steps()" [current]="current()" />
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
  readonly facts = signal<CaseCell[]>([]);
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
    it('shows the breadcrumb with the level badge, the unit with its mode and result, no ZED ID chip and the page buttons (2026-12-11)', () => {
      const head = el.querySelector('zed-case-header')!;
      expect(head.classList).toContain('zc-head');
      // 2026-12-11 (the user, approved design): Bronze / Silver / Gold beside the ZED ID of the breadcrumb, the mode in its old
      // place beside the unit name, and no ZED ID chip (the breadcrumb has it).
      expect([...head.querySelectorAll('.zc-crumb a, .zc-crumb span:not(.zc-sep):not(.zc-lvl)')].map((c) => c.textContent!.trim())).toEqual(['Home', 'ZEDMSME000005']);
      const lvl = head.querySelector('.zc-crumb .zc-lvl')!;
      expect(lvl.textContent!.trim()).toBe('Silver');
      expect(lvl.getAttribute('data-level')).toBe('silver');
      const title = head.querySelector('h2.zc-title')!;
      expect(title.firstElementChild!.textContent!.trim()).toBe('Pump Engineers');
      expect(title.querySelector('.zc-lvl')).toBeNull();
      expect([...title.querySelectorAll('[data-chip]')].map((c) => c.textContent!.trim())).toEqual(['Desktop', 'NC 1 open']);
      expect(title.querySelector('.zc-res.warn')!.textContent!.trim()).toBe('NC 1 open');
      expect(head.querySelector('.zc-chips')).toBeNull();
      expect(head.querySelector('.zc-actions button.back')).not.toBeNull();
    });

    it('shows the facts strip instead of the status line when the page gives facts (2026-12-06)', () => {
      fixture.componentInstance.facts.set([
        { label: 'Assessment agency', value: 'Agency One', sub: 'AGENCY1', key: 'agency' },
        { label: 'Completed', value: '02 Feb 2027', key: 'completed' },
      ]);
      fixture.detectChanges();
      const head = el.querySelector('zed-case-header')!;
      expect(head.querySelector('.zc-status')).toBeNull();
      const facts = [...head.querySelectorAll('.zc-facts .zc-fact')];
      expect(facts.map((f) => f.querySelector('dt')!.textContent!.trim())).toEqual(['Assessment agency', 'Completed']);
      expect(facts[0].querySelector('dd')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Agency One AGENCY1');
      expect(facts[0].querySelector('em')!.textContent!.trim()).toBe('AGENCY1');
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
    it('shows each card as a table, then the location card, and the timeline beside them (2026-12-06)', () => {
      const cards = [...el.querySelectorAll('zed-case-summary .zc-ov-main > .zc-card')];
      expect(cards.map((c) => c.querySelector('.zc-card-head .zc-card-title')!.textContent!.trim())).toEqual(['Unit', 'Assessment', 'Location']);
      expect(cards.every((c) => !!c.querySelector('.zc-card-head .zc-ico svg'))).toBe(true);
      // 2026-12-14 (Option A): Unit teal, Assessment blue, Location amber, Timeline purple.
      expect(cards.map((c) => c.querySelector('.zc-card-head')!.getAttribute('data-tone'))).toEqual([null, 'blue', 'amber']);
      expect(el.querySelector('zed-case-summary .zc-tl-card .zc-card-head')!.getAttribute('data-tone')).toBe('purple');
      expect(el.querySelector('zed-case-summary .zc-ov > .zc-tl-card .zc-card-title')!.textContent!.trim()).toBe('Timeline');
    });

    it('puts two label / value pairs on a row, a wide cell on its own row, and leaves out the rows without a value (2026-12-06)', () => {
      const rows = (key: string) => [...el.querySelectorAll(`[data-card="${key}"] table.zc-kv tr`)].map((tr) =>
        [...tr.querySelectorAll('td[data-cell]')].map((td) => td.getAttribute('data-cell')));
      // Unit: the empty Udyam number is left out.
      expect(rows('unit')).toEqual([['unit-name', 'level'], ['same-pan'], ['address']]);
      expect(el.querySelector('[data-cell="address"]')!.getAttribute('colspan')).toBe('3');
      expect(rows('assessment')).toEqual([['agency', 'assessor'], ['mode', 'result'], ['extra'], ['completed']]);
      expect([...el.querySelectorAll('[data-card="unit"] th[scope="row"]')].map((th) => th.textContent!.trim())).toEqual(['Unit name', 'Level', 'Same PAN units', 'Unit address']);
    });

    it('shows a bold level, the ID before the name, the result as a chip and the map on the location card', () => {
      const cell = (k: string) => el.querySelector(`[data-cell="${k}"]`)!;
      expect(cell('level').querySelector('.zc-strong')!.textContent!.trim()).toBe('Silver');
      expect(cell('agency').textContent!.replace(/\s+/g, ' ').trim()).toBe('Agency One AGENCY1');
      expect(cell('result').querySelector('.zc-res.warn')!.textContent!.trim()).toBe('NC 1 open');
      const loc = el.querySelector('[data-card="location"]')!;
      expect(loc.querySelector('iframe.zc-map-frame')!.getAttribute('src')).toBe('https://maps.google.com/maps?q=26.44,80.32&z=16&output=embed');
      expect(loc.querySelector('.zc-geo strong')!.textContent!.trim()).toBe('26.44, 80.32');
      expect(loc.querySelector<HTMLAnchorElement>('[data-map-point] a.zc-map-open')!.getAttribute('href')).toBe('https://www.google.com/maps?q=26.44,80.32');
    });

    it('lists the stages on the timeline: done, current and later, with their dates or "Not yet"', () => {
      const items = [...el.querySelectorAll('.zc-tl li')];
      expect(items.map((li) => li.className)).toEqual(['zc-tl-done', 'zc-tl-done', 'zc-tl-now', 'zc-tl-next', 'zc-tl-next']);
      expect(items.map((li) => li.querySelector('.zc-tl-t')!.textContent!.trim())).toEqual(['Documents submitted', 'Allotted', 'NCs closed', 'Verified', 'Certified']);
      expect(items[0].querySelector('.zc-tl-w')!.textContent!.trim()).toBe('18 Nov 2026');
      expect(items[4].querySelector('.zc-tl-w')!.textContent!.trim()).toBe('Not yet');
      expect(items[2].getAttribute('aria-current')).toBe('step');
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

  it('splits a level off the title', () => {
    expect(titleParts('Pump Engineers · Silver')).toEqual({ name: 'Pump Engineers', level: 'Silver' });
    expect(titleParts('Unit · ZED-X')).toEqual({ name: 'Unit', level: 'ZED-X' });
    expect(titleParts('Assessment details')).toEqual({ name: 'Assessment details', level: '' });
  });

  it('picks the header facts by key, leaving out the empty ones; by default the people, then the dates', () => {
    const cards: CaseCard[] = [{ title: 'A', icon: 'assessment', cells: [
      { label: 'Agency', value: 'Agency One', sub: 'AG1', personId: 'AG1', key: 'agency' },
      { label: 'Assessor', value: '', personId: '', key: 'assessor' },
      { label: 'Result', value: 'Certified', chip: 'good', key: 'result' },
      { label: 'Completed', value: '02 Feb 2027', key: 'completed' },
    ] }];
    expect(headFacts(cards, ['assessor', 'completed', 'agency']).map((f) => f.key)).toEqual(['completed', 'agency']);
    expect(headFacts(cards).map((f) => f.key)).toEqual(['agency', 'completed']);
  });

  it('moves a cell that is only coordinates to the location card', () => {
    const rows = factRows([
      { label: 'Address', value: 'Plot 1', wide: true, map: { coords: '1, 2', url: mapLink('1', '2') } },
      { label: 'Site location', value: '26.4, 80.3', map: { coords: '', url: mapLink('26.4', '80.3') } },
      { label: 'Mode', value: 'Onsite' },
    ]);
    expect(rows.map((r) => r.cells.map((c) => c.label))).toEqual([['Address'], ['Mode']]);
  });

  it('gives the distance between two points', () => {
    const m = distanceM({ lat: 16.3067, lng: 80.4365 }, { lat: 16.30742, lng: 80.43731 });
    expect(Math.round(m)).toBeGreaterThan(110);
    expect(Math.round(m)).toBeLessThan(125);
    expect(distanceText(m)).toMatch(/^1\d\d m$/);
    expect(distanceText(2400)).toBe('2.4 km');
  });

  it('formats coordinates and their map link', () => {
    expect(coords('', '')).toBe('');
    expect(coords('26.4', '')).toBe('26.4, —');
    expect(mapLink('26.4', '80.3')).toBe('https://www.google.com/maps?q=26.4,80.3');
    expect(mapLink('', '80.3')).toBe('');
    expect(mapLink('x', '80.3')).toBe('');
  });
});
