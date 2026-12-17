import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PRINT_PAGE } from '../report/report-page';
import { CaseStudy, CaseStudyFigure } from './case-study.api';
import { changeText, figureText } from './case-study-charts';
import { CaseStudyPage } from './case-study-page';

const fig = (o: Partial<CaseStudyFigure>): CaseStudyFigure => ({
  key: 'NumOfAccedents', kind: 'count', better: 'lower', before: '6', after: '1', beforeValue: 6, afterValue: 1,
  change: -83.3, changeKind: 'pct', tone: 'good', beforeOf: null, afterOf: null, ...o,
});

const study: CaseStudy = {
  zedId: 'ZEDMSME998301', level: 'Silver', levelName: 'Silver', fileName: 'ZEDMSME998301_Silver_Case_Study', preview: false,
  unit: { name: 'Shree Precision Components', place: 'Pune, Maharashtra', udyam: 'UDYAM-MH-26-0000000', enterpriseType: 'Small', sector: 'Machinery',
    organisation: 'Sample CO', from: '1 Oct 2026', to: '15 Dec 2026' },
  show: { results: true, journey: true, photos: true, technology: true, owner: true, team: true },
  headlines: [fig({})],
  groups: [{ key: 'safety', chart: 'bars', figures: [fig({})], mix: null, measuresBefore: null, measuresAfter: null }],
  journey: [{
    code: '2.1', name: 'Calibration', section: 'Quality', baseline: 'No', baselineTone: 'n', baselineDate: '1 Oct 2026',
    gaps: ['No calibration list'], plan: ['Prepare the list'], days: '30', technology: ['ERP'], rationale: 'Tracks due dates',
    review1: { result: 'Partial', tone: 'p', remarks: 'Half done', date: '1 Nov 2026' }, review2: { result: 'Yes', tone: 'y', remarks: 'Done', date: '15 Dec 2026' },
  }],
  alreadyInPlace: ['1.1 Vision'],
  photos: [{ kind: 'tour', title: 'Shop floor', columns: [
    { milestone: 1, photos: [{ url: '/api/report-pages/photo?t=a', taken: '1 Oct 2026', latitude: '18.6', longitude: '73.8' }] },
    { milestone: 3, photos: [] },
  ] }],
  owner: { name: 'R. Kumar', designation: 'Proprietor', photo: null, video: '/api/report-pages/video?t=v', videoQr: 'data:image/png;base64,AAAA', recordedAt: '15 Dec 2026' },
  team: [{ label: 'co', value: 'Sample CO' }],
  milestones: [{ number: 1, status: 'accepted', date: '1 Oct 2026' }, { number: 3, status: 'accepted', date: '16 Dec 2026' }],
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

  it('shows the unit its own study: cover, results, journey, photos, owner', async () => {
    const { fixture, http, el } = await open({ level: 'Silver' });
    http.expectOne('/api/msme/case-study/Silver').flush(study);
    await settle(fixture);
    expect(el.textContent).toContain('Shree Precision Components');
    expect([...el.querySelectorAll('section.rp-sheet')].map((s) => s.id)).toEqual(['cs-cover', 'cs-results', 'cs-journey', 'cs-photos', 'cs-owner']);
    expect(el.querySelector('.cs-tile')!.textContent).toContain('83.3%');
    expect(el.querySelector('zed-case-study-requirement')!.textContent).toContain('Prepare the list');
    expect(el.textContent).toContain('No photo at Milestone 3');
    expect(el.querySelector('#cs-owner img[src^="data:image/png"]')).not.toBeNull();
    http.verify();
  });

  it('opens a case for staff by ZED ID and leaves out the sections Admin switched off', async () => {
    const { fixture, http, el } = await open({ level: 'Silver', zedId: 'ZEDMSME998301' });
    http.expectOne('/api/staff/case-study/ZEDMSME998301/Silver')
      .flush({ ...study, show: { ...study.show, journey: false, photos: false }, journey: [], photos: [] });
    await settle(fixture);
    expect([...el.querySelectorAll('section.rp-sheet')].map((s) => s.id)).toEqual(['cs-cover', 'cs-results', 'cs-owner']);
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
    expect(changeText(fig({ change: 20, changeKind: 'pts' }))).toBe('▲ 20 pts');
    expect(changeText(fig({ change: null, changeKind: null }))).toBe('');
  });
});
