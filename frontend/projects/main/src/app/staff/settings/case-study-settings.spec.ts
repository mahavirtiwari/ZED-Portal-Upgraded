import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CaseStudyOptions, CaseStudySettingsResponse } from '../../case-study/case-study.api';
import { CaseStudySettingsPage } from './case-study-settings';

const options: CaseStudyOptions = {
  results: true, photos: true, owner: true,
  groups: [
    { key: 'safety', fields: ['NumOfAccedents'], chart: 'bars', headline: 'NumOfAccedents' },
    { key: 'finance', fields: [], chart: 'table', headline: null },
  ],
  evidencePhotos: true, photosPerSection: 1,
  unit: true, co: true, admin: true, email: true,
  savings: { show: true, headline: true, figures: true, hidden: ['cf_ot'] },
};

const response: CaseStudySettingsResponse = {
  options,
  customised: false,
  savingFields: [{ key: 'cf_energy', label: 'Savings from energy', section: 'Savings', on: true }, { key: 'cf_ot', label: 'Savings from overtime', section: 'Savings', on: false }],
  catalogue: [
    { key: 'safety', fields: [{ key: 'NumOfAccedents', better: 'lower', kind: 'count' }, { key: 'NumOfNearMisses', better: 'lower', kind: 'count' }], charts: ['bars', 'table'], measures: null },
    { key: 'finance', fields: [{ key: 'TurnOver', better: 'higher', kind: 'money' }], charts: ['bars', 'table'], measures: null },
  ],
};

describe('Case Study Settings (2026-12-17)', () => {
  let fixture: ComponentFixture<CaseStudySettingsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CaseStudySettingsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(CaseStudySettingsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/settings/case-study').flush(response);
    await settle();
  });

  afterEach(() => http.verify());

  const box = (selector: string) => el.querySelector(selector) as HTMLInputElement;
  const save = () => [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Save') as HTMLButtonElement;

  it('lists the figures of each group with the ticks saved', () => {
    expect(el.querySelectorAll('thead tr').length).toBeGreaterThan(0);
    expect(box('[data-group="safety"] [data-field="NumOfAccedents"]').checked).toBe(true);
    expect(box('[data-group="safety"] [data-field="NumOfNearMisses"]').checked).toBe(false);
    expect(save().disabled).toBe(true);
  });

  it('2026-12-23: offers only the three sections of the redesign, and photos per area 1, 2 or all', () => {
    expect([...el.querySelectorAll('[data-section]')].map((x) => x.getAttribute('data-section'))).toEqual(['results', 'photos', 'owner']);
    expect(el.querySelector('input[type="radio"]')).toBeNull();
    expect([...el.querySelectorAll('.cs-inline option')].map((x) => x.textContent!.trim())).toEqual(['1', '2', 'All']);
  });

  it('2026-12-23: the Savings analysis page has its switches and a tick for each savings field of App Forms', async () => {
    const card = el.querySelector('[data-savings]')!;
    expect([...card.querySelectorAll('[data-saving]')].map((x) => [x.getAttribute('data-saving'), (x as HTMLInputElement).checked])).toEqual([['cf_energy', true], ['cf_ot', false]]);
    expect(card.textContent).toContain('(switched off in App Forms)');
    for (const s of ['[data-savings-key="headline"]', '[data-saving="cf_ot"]']) box(s).click();
    await settle();
    save().click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect((put.request.body as CaseStudyOptions).savings).toEqual({ show: true, headline: false, figures: true, hidden: [] });
    put.flush({ message: 'Saved.' });
    await settle();
    http.expectOne('/api/staff/settings/case-study').flush({ ...response, savingFields: [] });
    await settle();
    expect(el.querySelector('[data-savings]')!.textContent).toContain('No savings fields yet');
  });

  it('saves a new tick; switching units off also stops the mail', async () => {
    const near = box('[data-group="safety"] [data-field="NumOfNearMisses"]');
    near.click();
    near.dispatchEvent(new Event('change'));
    const unit = box('[data-access="unit"]');
    unit.click();
    unit.dispatchEvent(new Event('change'));
    await settle();
    expect(box('[data-access="email"]').disabled).toBe(true);
    save().click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/settings/case-study');
    const sent = put.request.body as CaseStudyOptions;
    expect(sent.groups.find((g) => g.key === 'safety')!.fields).toEqual(['NumOfAccedents', 'NumOfNearMisses']);
    expect(sent.unit).toBe(false);
    expect(sent.email).toBe(false);
    put.flush({ message: 'Case study settings saved.' });
    await settle();
    http.expectOne('/api/staff/settings/case-study').flush({ ...response, options: sent, customised: true });
    await settle();
    expect(el.textContent).toContain('Case study settings saved.');
  });
});
