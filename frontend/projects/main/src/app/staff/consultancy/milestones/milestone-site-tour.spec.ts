import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MilestoneSiteTour } from './milestone-site-tour';
import type { MilestonePhoto, MilestoneTourSection } from './milestones.api';

const section = (id: string, number: number, title: string, min: number, max: number, photoIds: number[], extra: Partial<MilestoneTourSection> = {}): MilestoneTourSection =>
  ({ id, number, title, hint: title + ' hint', min, max, levels: [], nicSectors: [], photoIds, ...extra });

const photo = (id: number, ncCount: number, name: string, extra: Partial<MilestonePhoto> = {}): MilestonePhoto =>
  ({ id, name, url: `/files/${id}.jpg`, createdDate: null, ncCount, assessorId: 'ZEDCC0015', ...extra });

// 2026-12-01 (approved): the Site tour tab, one card per Admin section with its own Milestone 1 / Milestone 3 switch.
describe('MilestoneSiteTour', () => {
  let fixture: ComponentFixture<MilestoneSiteTour>;
  const el = () => fixture.nativeElement as HTMLElement;
  const card = (key: string) => el().querySelector(`[data-section="${key}"]`) as HTMLElement;
  const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();

  function render(photos: MilestonePhoto[], milestone = 1) {
    fixture = TestBed.createComponent(MilestoneSiteTour);
    fixture.componentRef.setInput('sections', [
      section('entrance', 1, 'Unit Entrance & Signage', 1, 2, [1, 4]),
      section('inward', 2, 'Raw Material Inward & Store', 2, 3, [2], { levels: ['Gold'], nicSectors: ['24'] }),
      section('production', 3, 'Production / Machine Shop', 3, 5, []),
    ]);
    fixture.componentRef.setInput('photos', photos);
    fixture.componentRef.setInput('zedId', 'ZEDMSME000836');
    fixture.componentRef.setInput('milestone', milestone);
    fixture.detectChanges();
  }

  beforeEach(() => TestBed.configureTestingModule({ imports: [MilestoneSiteTour] }));

  const pick = (key: string) => { (el().querySelector(`[data-tour-chip="${key}"]`) as HTMLButtonElement).click(); fixture.detectChanges(); };
  const view = (v: string) => { (el().querySelector(`[data-tour-view="${v}"]`) as HTMLButtonElement).click(); fixture.detectChanges(); };

  it('lists the sections with each milestone against its minimum and shows one section at a time (2026-12-14)', () => {
    render([
      photo(1, 1, '1. Unit Entrance & Signage - gate'),
      photo(2, 1, '2. Raw Material Inward & Store'),
      photo(4, 3, '1. Unit Entrance & Signage - board'),
      photo(9, 1, 'old app photo'),
    ]);
    // The left panel (2026-12-15, option B): number and name, a dot per section (green: the page's milestone has its minimum).
    const items = Array.from(el().querySelectorAll('.st-si')).map((c) => Array.from(c.children).map(text).join(' ').trim());
    expect(items).toEqual(['1 Unit Entrance & Signage', '2 Raw Material Inward & Store', '3 Production / Machine Shop', '· Other photos']);
    const dot = (k: string) => el().querySelector(`[data-tour-chip="${k}"] [data-tour-dot]`)?.getAttribute('data-tour-dot');
    expect(['entrance', 'inward', 'production', '__other'].map(dot)).toEqual(['met', 'short', 'short', undefined]);
    expect(el().querySelector('[data-tour-chip="inward"] [data-tour-dot]')!.getAttribute('title')).toBe('1 of min 2');
    // No summary row, no M1 / M3 columns.
    expect(el().querySelector('[data-tour-summary]')).toBeNull();
    expect(el().querySelector('[data-tour-count]')).toBeNull();
    // One section at a time: the first opens, as Compare when both milestones have photos.
    expect(Array.from(el().querySelectorAll('[data-section]')).map((c) => c.getAttribute('data-section'))).toEqual(['entrance']);
    expect(card('entrance').querySelector('[data-tour-compare]')).not.toBeNull();
    expect(card('entrance').querySelectorAll('[data-tour-photo]').length).toBe(2);
    expect(text(card('entrance').querySelector('.mst-seg'))).toBe('Milestone 1 · 1 Milestone 3 · 1 Compare');
    // Each photo has where and when it was taken on the picture.
    expect(card('entrance').querySelector('.st-ph [data-geo]')).not.toBeNull();

    pick('inward');
    expect(card('inward').querySelector('[data-tour-compare]')).toBeNull();
    expect(text(card('inward').querySelector('.st-count'))).toBe('1 of min 2');
    expect(card('inward').querySelector('.st-count')!.classList).toContain('short');
    pick('production');
    expect(text(card('production'))).toContain('No photo taken at milestone 1 for this section.');
  });

  it('compares the same photo of each milestone and says where one was not taken', () => {
    render([photo(1, 1, '1. Unit Entrance & Signage - gate'), photo(4, 1, '1. Unit Entrance & Signage - board'), photo(5, 3, '1. Unit Entrance & Signage - new board')],
      1);
    fixture.componentRef.setInput('sections', [section('entrance', 1, 'Unit Entrance & Signage', 1, 2, [1, 4, 5])]);
    fixture.detectChanges();
    const cmp = card('entrance').querySelector('[data-tour-compare]')!;
    expect(cmp.querySelectorAll('[data-tour-photo]').length).toBe(3);
    expect(text(cmp.querySelector('[data-tour-missing]'))).toBe('Not taken at milestone 3');
    view('1');
    expect(card('entrance').querySelector('[data-tour-compare]')).toBeNull();
    expect(card('entrance').querySelectorAll('[data-tour-photo]').length).toBe(2);
  });

  it('says "not yet" before milestone 3 has photos, and has no Compare then', () => {
    render([photo(1, 1, '1. Unit Entrance & Signage - gate'), photo(2, 1, '2. Raw Material Inward & Store')]);
    expect(text(card('entrance').querySelector('.mst-seg'))).toBe('Milestone 1 · 1 Milestone 3 · not yet');
    view('3');
    // The dots follow the milestone picked: nothing at milestone 3 yet.
    expect(el().querySelector('[data-tour-chip="entrance"] [data-tour-dot]')!.getAttribute('data-tour-dot')).toBe('short');
    expect(text(card('entrance').querySelector('.st-count'))).toBe('0 of min 1');
    expect(card('entrance').querySelectorAll('[data-tour-photo]').length).toBe(0);
    // The view stays as the section changes.
    pick('inward');
    expect(card('inward').querySelector('.mst-seg button.on')!.textContent).toContain('Milestone 3');
  });

  it('starts on milestone 3 once the unit is there (no milestone 1 photo to compare)', () => {
    render([photo(4, 3, '1. Unit Entrance & Signage')], 3);
    expect(card('entrance').querySelector('.mst-seg button.on')!.textContent).toContain('Milestone 3');
  });

  it('opens no side panel: no View details (2026-12-15)', () => {
    render([photo(2, 1, '2. Raw Material Inward & Store - GRN')]);
    pick('inward');
    expect(el().querySelector('.mst-view')).toBeNull();
    expect(el().textContent).not.toContain('View details');
  });
});
