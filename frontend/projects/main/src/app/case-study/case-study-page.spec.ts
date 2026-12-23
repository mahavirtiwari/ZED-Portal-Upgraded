import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PRINT_PAGE } from '../report/report-page';
import { CaseStudy, CaseStudyFigure, CaseStudyGroupView } from './case-study.api';
import { changeText, changeWords, figureText } from './case-study-figures';
import { figurePages, glance, photoPages, unitLayout } from './case-study-layout';
import { CaseStudyPage } from './case-study-page';

const fig = (o: Partial<CaseStudyFigure>): CaseStudyFigure => ({
  key: 'NumOfAccedents', kind: 'count', better: 'lower', before: '6', after: '1', beforeValue: 6, afterValue: 1,
  change: -83.3, changeKind: 'pct', tone: 'good', beforeOf: null, afterOf: null, ...o,
});

const worse = fig({ key: 'NumOfNearMisses', before: '2', after: '4', beforeValue: 2, afterValue: 4, change: 100, tone: 'bad' });
const group = (o: Partial<CaseStudyGroupView>): CaseStudyGroupView => ({ key: 'safety', chart: 'bars', figures: [fig({})], mix: null, measuresBefore: null, measuresAfter: null, ...o });

const study: CaseStudy = {
  zedId: 'ZEDMSME998301', level: 'Silver', levelName: 'Silver', badge: 'data:image/png;base64,AAAA', fileName: 'ZEDMSME998301_Silver_Case_Study', preview: false,
  unit: {
    name: 'Shree Precision Components', address: 'Plot 1, Bhosari, PUNE, MAHARASHTRA-411026', latitude: '18.6', longitude: '73.8', udyam: 'UDYAM-MH-26-0000000',
    enterpriseType: 'Small', nic: [{ digits: '2-digit', name: 'Division', code: '25', description: 'Manufacture of fabricated metal products, except machinery' }],
    products: ['Shafts', 'Bushes'], exterior: { url: '/api/report-pages/photo?t=e', taken: '1 Oct 2026', latitude: '18.6', longitude: '73.8' },
    from: '1 Oct 2026', to: '15 Dec 2026', days: 76,
  },
  show: { results: true, photos: true, owner: true },
  headlines: [fig({})],
  groups: [group({ figures: [fig({}), worse] })],
  photos: [{ kind: 'tour', title: '1. Shop floor', before: [{ url: '/api/report-pages/photo?t=a', taken: '1 Oct 2026', latitude: '18.6', longitude: '73.8' }], after: [] }],
  owner: { name: 'R. Kumar', designation: 'Proprietor', photo: null, video: '/api/report-pages/video?t=v', videoQr: 'data:image/png;base64,AAAA', recordedAt: '15 Dec 2026' },
};

async function settle(fixture: { detectChanges(): void; whenStable(): Promise<unknown> }) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('Handholding case study (2026-12-17)', () => {
  let printed = 0;

  async function open(inputs: Record<string, unknown>) {
    printed = 0;
    await TestBed.configureTestingModule({
      imports: [CaseStudyPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: PRINT_PAGE, useValue: () => { printed++; } }],
    }).compileComponents();
    const fixture = TestBed.createComponent(CaseStudyPage);
    for (const [k, v] of Object.entries(inputs)) fixture.componentRef.setInput(k, v);
    const http = TestBed.inject(HttpTestingController);
    await settle(fixture);
    return { fixture, http, el: fixture.nativeElement as HTMLElement };
  }

  const pages = (el: HTMLElement) => [...el.querySelectorAll('section.rp-sheet')].map((s) => s.id);

  it('2026-12-23: shows the unit its own study: cover, the unit, results, all figures, photos, owner, back page', async () => {
    const { fixture, http, el } = await open({ level: 'Silver' });
    http.expectOne('/api/msme/case-study/Silver').flush(study);
    await settle(fixture);
    expect(pages(el)).toEqual(['cs-cover', 'cs-unit', 'cs-results', 'cs-figures', 'cs-photos', 'cs-owner', 'cs-back']);
    const cover = el.querySelector('#cs-cover')!.textContent!;
    expect(cover).toContain('Plot 1, Bhosari, PUNE, MAHARASHTRA-411026');
    expect(cover).toContain('73.8');
    // Asked to be removed: the ZED ID and the Consultant Organisation on the pages, and the milestones' numbers.
    const sheets = el.querySelector('main')!.textContent!;
    expect(sheets).not.toContain('ZEDMSME998301');
    expect(sheets).not.toMatch(/Milestone|Consultant Organisation:/);
    expect(el.querySelector('#cs-unit .cs-size .cs-on')!.textContent).toContain('Small');
    expect(el.querySelector('#cs-unit')!.textContent).toContain('Manufacture of fabricated metal products, except machinery');
    expect([...el.querySelectorAll('.cs-ft b')].map((b) => b.textContent)).toEqual(['2', '3', '4', '5', '6']);
    expect(el.querySelector('#cs-photos')!.textContent).toContain('No photo after the handholding');
    expect(el.querySelector('#cs-owner img[src^="data:image/png"]')).not.toBeNull();
    http.verify();
  });

  it('2026-12-23: the results show only what improved; every figure is in the table with its result', async () => {
    const { fixture, http, el } = await open({ level: 'Silver' });
    http.expectOne('/api/msme/case-study/Silver').flush(study);
    await settle(fixture);
    const results = el.querySelector('#cs-results')!;
    expect(results.querySelector('.cs-don b')!.textContent).toBe('1');
    expect(results.textContent).toContain('of 2 figures improved');
    expect(results.querySelector('.cs-hls')!.textContent).toContain('83%');
    expect(results.textContent).not.toContain('Near misses');
    const table = el.querySelector('#cs-figures')!;
    expect(table.textContent).toContain('Near misses');
    expect([...table.querySelectorAll('.cs-chip')].map((c) => c.textContent)).toEqual(['Improved', 'Not improved']);
  });

  it('opens a case for staff by ZED ID and leaves out what Admin switched off, was not recorded or did not improve', async () => {
    const { fixture, http, el } = await open({ level: 'Silver', zedId: 'ZEDMSME998301', round: 1 });
    http.expectOne('/api/staff/case-study/ZEDMSME998301/Silver?round=1').flush({
      ...study, show: { ...study.show, photos: false }, photos: [], headlines: [], groups: [group({ figures: [worse] })],
      unit: { ...study.unit, exterior: null, products: [], nic: [], udyam: '', latitude: '', longitude: '' },
    });
    await settle(fixture);
    expect(pages(el)).toEqual(['cs-cover', 'cs-unit', 'cs-figures', 'cs-owner', 'cs-back']);
    expect(el.querySelector('#cs-cover')!.textContent).not.toContain('Latitude');
    expect(el.querySelector('#cs-unit')!.textContent).not.toMatch(/Udyam|Products|NIC/);
    (el.querySelector('.rp-toolbar button') as HTMLButtonElement).click();
    expect(printed).toBe(1);
  });

  it('says so when the study is not available', async () => {
    const { fixture, http, el } = await open({ level: 'Silver' });
    http.expectOne('/api/msme/case-study/Silver').flush(null, { status: 404, statusText: 'Not Found' });
    await settle(fixture);
    expect(el.querySelector('.rp-state')).not.toBeNull();
  });

  it('2026-12-17: a login kept out by the Admin is told so, not shown "Forbidden"', async () => {
    const { fixture, http, el } = await open({ zedId: 'ZEDMSME998301', level: 'Silver' });
    http.expectOne('/api/staff/case-study/ZEDMSME998301/Silver').flush({ title: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    await settle(fixture);
    expect(el.querySelector('.rp-state')!.textContent).toContain('not open to your login');
    expect(el.querySelector('.rp-state')!.textContent).not.toContain('Forbidden');
  });

  it('writes money in Indian grouping and changes in per cent or points', () => {
    expect(figureText(fig({ kind: 'money', before: '1,00,00,000', beforeValue: 10000000 }), 'before')).toBe('₹1,00,00,000');
    expect(figureText(fig({ kind: 'pct', after: '4.6', afterValue: 4.6 }), 'after')).toBe('4.6%');
    expect(changeText(fig({}))).toBe('▼ 83.3%');
    expect(changeText(fig({ change: 20, changeKind: 'pts' }))).toBe('▲ 20 points');
    expect(changeText(fig({ change: null, changeKind: null }))).toBe('');
    expect(changeText(fig({ change: 0, tone: 'flat' }))).toBe('0%');
    expect(changeWords(fig({}))).toBe('83% lower');
    expect(changeWords(fig({ change: -2.7, changeKind: 'pts' }))).toBe('2.7 points lower');
    // From a baseline of 0 there is no per cent: the amount itself.
    expect(changeWords(fig({ beforeValue: 0, afterValue: 9000, change: null, changeKind: null }))).toBe('9,000 more');
  });

  // The Admin's figures: every group of the catalogue with all of its figures, all improved.
  const sizes: [string, string, number][] = [['safety', 'bars', 4], ['delivery', 'gauge', 1], ['maintenance', 'bars', 2], ['energy', 'share', 2],
    ['environment', 'bars', 11], ['hr', 'bars', 2], ['quality', 'bars', 7], ['resources', 'bars', 7], ['finance', 'bars', 2]];
  const many = (n: (count: number) => number) => sizes.map(([key, chart, count]) => group({
    key, chart, figures: Array.from({ length: n(count) }, (_, i) => fig({ key: `${key}${i}`, ...(chart === 'gauge' ? { beforeOf: 10, afterOf: 10 } : {}) })),
    mix: chart === 'share' ? { before: [{ source: 'Electri', share: 100 }], after: [{ source: 'Electri', share: 90 }] } : null,
  }));

  it('2026-12-23: the results take one page, or two with every figure ticked, and no group is lost', () => {
    const one = glance(many((n) => Math.min(n, 1)), 5);
    expect(one.pages.length).toBe(1);
    const all = glance(many((n) => n), 5);
    expect(all).toMatchObject({ improved: 38, total: 38 });
    expect(all.pages.length).toBe(2);
    expect(all.pages.flatMap((p) => [...p.left, ...p.right]).map((g) => g.key).sort()).toEqual(sizes.map(([k]) => k).sort());
    // "Table only" and a group without an improved figure are not drawn, but their figures count.
    const few = glance([group({}), group({ key: 'quality', chart: 'table' }), group({ key: 'finance', figures: [worse] })], 0);
    expect(few).toMatchObject({ improved: 2, total: 3 });
    expect(few.pages[0].left.map((g) => g.key)).toEqual(['safety']);
  });

  it('2026-12-23: the all-figures table goes on overleaf with the group named again', () => {
    const rows = figurePages(many((n) => n));
    expect(rows.length).toBe(2);
    expect(rows.flat().filter((r) => r.kind === 'figure').length).toBe(38);
    expect(rows.every((r) => r[0].kind === 'group')).toBe(true);
  });

  it('2026-12-23: the unit stays one page: codes and products side by side, one under the other when long, the rest counted', () => {
    const names = (n: number) => Array.from({ length: n }, (_, i) => `Product number ${i}`);
    const unit = (n: number) => ({ ...study.unit, products: names(n) });
    expect(unitLayout(unit(10))).toMatchObject({ stacked: false, low: false, more: 0 });
    expect(unitLayout(unit(24))).toMatchObject({ stacked: true, low: false, more: 0 });
    const long = unitLayout(unit(200));
    expect(long).toMatchObject({ stacked: true, low: true });
    expect(long.products.length + long.more).toBe(200);
    const nic = ['2-digit', '4-digit', '5-digit'].map((digits) => ({ digits, name: '', code: '25', description: 'x'.repeat(120) }));
    expect(unitLayout({ ...unit(3), nic }).stacked).toBe(true);
  });

  it('2026-12-23: three photo pairs a page; an empty side is marked only where the area has no photo then', () => {
    const photo = { url: 'u', taken: '', latitude: '', longitude: '' };
    const out = photoPages([
      { kind: 'tour', title: 'A', before: [photo, photo], after: [photo] }, { kind: 'tour', title: 'B', before: [], after: [photo, photo] },
    ]);
    expect(out.map((p) => p.length)).toEqual([3, 1]);
    expect(out[0].map((p) => [p.first, p.noBefore, p.noAfter])).toEqual([[true, false, false], [false, false, false], [true, true, false]]);
    expect(out[1][0]).toMatchObject({ title: 'B', first: true, noBefore: false });
  });
});
