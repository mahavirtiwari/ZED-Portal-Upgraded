import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { SchemeEditorPage } from './scheme-editor';
import { SchemeDefinition, gradingSummary } from './schemes-admin.api';
import { formatBound, parseBound } from './field-dialog';

describe('SchemeEditorPage', () => {
  let fixture: ComponentFixture<SchemeEditorPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const url = '/api/staff/settings/schemes';
  const definition = (): SchemeDefinition => ({
    code: 'FA_STATE', name: 'State FA', active: false, orderNo: 2,
    card: { title: 'State FA', highlight: '75%', details: null, icon: 'rupee' },
    activation: { mode: 'Levels', levels: ['Bronze', 'Silver'] },
    grading: { mode: 'Level', rows: [{ key: 'Bronze', sharePercent: 75, maxAmount: 50000 }, { key: 'Silver', sharePercent: 75, maxAmount: 50000 }] },
    form: {
      blocks: { disclaimer: true, instructions: true, unitConfirm: true, bankAccount: true, declaration: true },
      sections: [{
        key: 'certificate', title: 'Certification details', help: null, repeating: false, minItems: 1, maxItems: 1, pick: null,
        fields: [
          { key: 'certificate_no', label: 'Certificate Number', type: 'text', required: true, assessorChecks: true, maxLength: 50, options: [], isClaim: false },
          { key: 'amount_paid', label: 'Amount Paid', type: 'amount', required: true, assessorChecks: true, min: 1, max: 100000000, options: [], isClaim: true },
          { key: 'invoice_copy', label: 'Copy of Invoice', type: 'document', required: true, assessorChecks: true, options: [], isClaim: false, maxFiles: 1 },
        ],
      }],
      rules: [],
    },
    verification: { flow: 'Desktop', correctionRounds: 2, correctionDays: 30, autoAllot: true },
  });
  const meta = {
    schemes: [], templates: ['FA', 'TU'], sizes: ['Micro', 'Small', 'Medium'],
    levels: [{ code: 'Bronze', name: 'Bronze' }, { code: 'Silver', name: 'Silver' }, { code: 'Gold', name: 'Gold' }, { code: 'ZEDX', name: 'ZED-X' }],
  };

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (scope: Element, label: string) => [...scope.querySelectorAll('button')].find((b) => b.textContent!.trim() === label) as HTMLButtonElement;
  const tab = async (name: string) => { (el.querySelector(`[data-tab="${name}"]`) as HTMLButtonElement).click(); await settle(); };
  const type = (sel: string, value: string) => {
    const input = el.querySelector(sel) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SchemeEditorPage],
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ code: 'FA_STATE' }) } } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(SchemeEditorPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(url).flush(meta);
    http.expectOne(`${url}/FA_STATE`).flush(definition());
    await settle();
    http.expectOne('/api/staff/fees/subsidy-switches').flush({ ready: true, off: [{ category: 8, reason: 'x', by: null, on: null }] });
    await settle();
  });

  afterEach(() => http.verify());

  it('loads the scheme with its card and activation', () => {
    expect(el.querySelector('h3')!.textContent).toContain('State FA');
    expect((el.querySelector('#se-title') as HTMLInputElement).value).toBe('State FA');
    expect(el.querySelector('[data-level="Bronze"]')!.classList).toContain('on');
    expect(el.querySelector('[data-level="Gold"]')!.classList).not.toContain('on');
    expect(el.querySelector('[data-level="ZEDX"]')!.textContent).toContain('ZED-X');
  });

  it('switches the activation to Registration and fits the grading', async () => {
    (el.querySelector('[data-mode="Registration"]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('[data-level="Bronze"]')!.classList).not.toContain('on');
    await tab('grading');
    const keys = [...el.querySelectorAll('.se-grades select option')].map((o) => o.textContent!.trim());
    expect(keys).toEqual(['Registration', 'All']);
    (el.querySelector('[data-grading="Size"]') as HTMLButtonElement).click();
    await settle();
    // 2026-11-23: by size, every size gets its row at once (Save was refused "add the share and maximum of Micro enterprises").
    expect([...el.querySelectorAll('.se-grades tbody select')].map((x) => (x as HTMLSelectElement).value)).toEqual(['Micro', 'Small', 'Medium']);
    expect((el.querySelector('#se-add-grade') as HTMLButtonElement).disabled).toBe(true);
    expect(el.querySelector('[data-tab="grading"] .se-issue')).toBeNull();
  });

  it('marks the tab to fix and does not send, counts the unsaved changes and discards them (2026-11-23 design)', async () => {
    expect(el.querySelector('#se-dirty')).toBeNull();
    // Ticking Gold adds its grading row with the first row's share and maximum.
    (el.querySelector('[data-level="Gold"]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('#se-dirty')!.textContent).toContain('2 unsaved changes');   // card and grading
    await tab('grading');
    expect(el.querySelectorAll('.se-grades tbody tr').length).toBe(3);
    expect(el.querySelector('#se-example')!.textContent).toContain('Example: a claim of ₹80,000 (Bronze) pays ₹50,000 (the maximum)');
    // A row removed: Save opens the tab and says what is missing, without sending.
    const removes = [...el.querySelectorAll('.se-grades tbody .btn-outline-danger')] as HTMLButtonElement[];
    removes[2].click();
    await settle();
    await tab('card');
    expect(el.querySelector('[data-tab="grading"] .se-issue')!.textContent).toContain('1 to fix');
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    http.expectNone((r) => r.method === 'PUT');
    expect(el.querySelector('[data-tab="grading"]')!.classList).toContain('active');
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Grading: add a row for Gold.');
    // Discard: back to the saved scheme.
    (el.querySelector('#se-discard') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('#se-dirty')).toBeNull();
    expect(el.querySelectorAll('.se-grades tbody tr').length).toBe(2);
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
  });

  it('previews the dashboard card as it is typed', async () => {
    type('#se-highlight', 'Up to Rs. 1,00,000');
    await settle();
    const preview = el.querySelector('#se-preview')!;
    expect(preview.querySelector('.se-pcard-title')!.textContent).toContain('State FA');
    expect(preview.querySelector('.se-pcard-hl')!.textContent).toContain('Up to Rs. 1,00,000');
    expect(preview.textContent).toContain('Off: units do not see this card.');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
  });

  it('edits a field, adds an "Add more" section with a field and saves', async () => {
    await tab('form');
    // Edit the certificate number's label.
    button(el.querySelector('tr[data-key="certificate_no"]')!, 'Edit').click();
    await settle();
    expect((el.querySelector('#fd-key') as HTMLInputElement).disabled).toBe(true);
    type('#fd-label', 'Certificate No.');
    await settle();
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('tr[data-key="certificate_no"]')!.textContent).toContain('Certificate No.');

    // A new "Add more" section: its key follows the title while new.
    (el.querySelector('#se-add-repeating') as HTMLButtonElement).click();
    await settle();
    type('#se-sec-title', 'Machines bought');
    await settle();
    expect((el.querySelector('#se-sec-key') as HTMLInputElement).value).toBe('machines_bought');
    const pick = el.querySelector('#se-sec-pick') as HTMLSelectElement;
    pick.value = 'Technologies';
    pick.dispatchEvent(new Event('change'));
    await settle();
    (el.querySelector('#se-add-field') as HTMLButtonElement).click();
    await settle();
    type('#fd-label', 'Invoice date');
    const ty = el.querySelector('#fd-type') as HTMLSelectElement;
    ty.value = 'date';
    ty.dispatchEvent(new Event('change'));
    await settle();
    expect((el.querySelector('#fd-key') as HTMLInputElement).value).toBe('invoice_date');
    const min = el.querySelector('#fd-date-min') as HTMLSelectElement;
    // 2026-12-29 (the user, rule 19): a new date field starts with the unit's registration date to today; the registration is a
    // choice of the earliest date only.
    const max = el.querySelector('#fd-date-max') as HTMLSelectElement;
    expect([min.selectedOptions[0].textContent!.trim(), max.selectedOptions[0].textContent!.trim()]).toEqual(["From the unit's registration date", 'Today']);
    expect(el.querySelector('#fd-date-max option[value="registered"]')).toBeNull();
    const preview = () => el.querySelector('#fd-date-preview')?.textContent?.trim() ?? '';
    expect(preview()).toBe("From the unit's registration date to today");
    min.value = 'certified';
    min.dispatchEvent(new Event('change'));
    await settle();
    expect(preview()).toBe('From the certification date to today');
    min.value = 'registered';
    min.dispatchEvent(new Event('change'));
    await settle();
    (el.querySelector('#fd-ok') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('tr[data-key="invoice_date"] [data-date-limits]')!.textContent!.trim()).toBe("From the unit's registration date to today");

    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${url}/FA_STATE`);
    const body = put.request.body as SchemeDefinition;
    expect(body.form.sections[0].fields[0].label).toBe('Certificate No.');
    const added = body.form.sections[1];
    expect(added).toEqual(expect.objectContaining({ key: 'machines_bought', title: 'Machines bought', repeating: true, minItems: 1, maxItems: 10 }));
    expect(added.pick).toEqual(expect.objectContaining({ kind: 'Technologies', sectorFilter: true, noRepeat: true }));
    expect(added.fields).toEqual([expect.objectContaining({ key: 'invoice_date', type: 'date', dateMin: 'registered', dateMax: 'today', maxLength: null })]);
    put.flush({ title: 'Grading: the share is 0–100 %.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('the share is 0–100 %');
    // The server's refusal opens its tab.
    expect(el.querySelector('[data-tab="grading"]')!.classList).toContain('active');
  });

  it('sets the verification and shows the server message on save', async () => {
    await tab('verification');
    type('#se-rounds', '4');
    expect(el.querySelector('#se-photos-max')).toBeNull();
    (el.querySelector('input[value="DesktopOnsite"]') as HTMLInputElement).click();
    await settle();
    // Phase 2: the onsite photos per item (min / max) of the Desktop + Onsite flow.
    type('#se-photos-max', '4');
    await settle();
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body.verification).toEqual({ flow: 'DesktopOnsite', correctionRounds: 4, correctionDays: 30, autoAllot: true, onsitePhotosMin: 1, onsitePhotosMax: 4 });
    put.flush({ message: 'Scheme saved.' });
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Scheme saved.');
    expect(el.querySelector('#se-dirty')).toBeNull();
  });

  // 2026-11-20: the scheme's own disclaimer, instructions and declaration.
  it('rule 64: the bank account is checked at the desktop only, or at the visit too', async () => {
    await tab('form');
    // Without an onsite visit there is nothing to choose.
    expect(el.querySelector('#sf-bank-stage')).toBeNull();
    await tab('verification');
    (el.querySelector('input[value="DesktopOnsite"]') as HTMLInputElement).click();
    await settle();
    await tab('form');
    const select = el.querySelector('#sf-bank-stage') as HTMLSelectElement;
    expect(select.selectedIndex).toBe(0);
    select.selectedIndex = 1;
    select.dispatchEvent(new Event('change'));
    await settle();
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body.form.blocks.bankAtVisit).toBe(true);
    put.flush({ message: 'Scheme saved.' });
    await settle();
  });

  it('edits the applicant texts of the scheme and saves them trimmed', async () => {
    await tab('form');
    // 2026-11-24 (redesign): each text opens in the side drawer; Apply puts it in the scheme, Save sends it.
    const edit = async (text: string, value: string) => {
      (el.querySelector(`button[data-text="${text}"]`) as HTMLButtonElement).click();
      await settle();
      const t = el.querySelector('#se-text-area') as HTMLTextAreaElement;
      t.value = value;
      t.dispatchEvent(new Event('input'));
      await settle();
      (el.querySelector('#se-text-apply') as HTMLButtonElement).click();
      await settle();
    };
    await edit('disclaimer', '  Line 1\nLine 2  ');
    await edit('instructions', '   ');
    await edit('declaration', 'We declare.');
    expect(el.querySelector('[data-block="disclaimer"] .sf-badge')!.textContent).toContain('Own text · 2 lines');
    expect(el.querySelector('[data-block="instructions"] .sf-badge')!.textContent).toContain('Common wording');
    expect(el.querySelector('#se-text-drawer')).toBeNull();
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect([put.request.body.disclaimer, put.request.body.instructions, put.request.body.declaration]).toEqual(['Line 1\nLine 2', null, 'We declare.']);
    put.flush({ message: 'Scheme saved.' });
    await settle();
  });

  // 2026-11-24 (the user: "Micro 80 + 10"): the additional share by enterprise size, on top of the level's share.
  // 2026-12-29 (the user: "the additional benefit is not for the sizes"): only for a scheme that already has one, until it is emptied.
  it('offers the additional share by enterprise size only to a scheme that already has it, until it is emptied', async () => {
    await tab('grading');
    expect(el.querySelector('#se-size-extra')).toBeNull();
    (fixture.componentInstance as unknown as { hasSizeExtra: { set(v: boolean): void } }).hasSizeExtra.set(true);
    await settle();
    type('#se-size-Micro', '10');
    type('#se-size-Small', '5');
    await settle();
    expect(el.querySelector('tr[data-size="Micro"] .sg-total')!.textContent).toContain('85%');
    expect(el.querySelector('tr[data-size="Medium"] .sg-total')!.textContent).toContain('75%');
    type('#se-try-bill', '40000');
    await settle();
    expect(el.querySelector('#se-try-out')!.textContent).toContain('85% of ₹40,000 = ₹34,000');
    type('#se-try-bill', '80000');
    await settle();
    expect(el.querySelector('#se-try-out')!.textContent).toContain('= ₹50,000 (the maximum)');
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body.grading.sizeAdditional).toEqual([{ size: 'Micro', additionalPercent: 10 }, { size: 'Small', additionalPercent: 5 }]);
    put.flush({ message: 'Scheme saved.' });
    await settle();
    expect(el.querySelector('#se-size-extra')).not.toBeNull();
    type('#se-size-Micro', '');
    type('#se-size-Small', '');
    await settle();
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const emptied = http.expectOne((r) => r.method === 'PUT');
    expect(emptied.request.body.grading.sizeAdditional).toEqual([]);
    emptied.flush({ message: 'Scheme saved.' });
    await settle();
    expect(el.querySelector('#se-size-extra')).toBeNull();
  });

  // 2026-12-29 (the user's rule 5): 75% is 75% for everyone; the special categories are always listed, blank = 0.
  it('lists the special categories, blank as 0, and adds what the Admin enters', async () => {
    await tab('grading');
    expect(el.querySelector('#se-tu-note')).toBeNull();
    expect(el.querySelectorAll('#se-category-extra tbody tr').length).toBe(8);
    expect([...el.querySelectorAll('#se-category-extra tbody input')].every((i) => (i as HTMLInputElement).value === '')).toBe(true);
    expect([...el.querySelectorAll('#se-category-extra .sg-total')].every((x) => x.textContent!.trim() === '75%')).toBe(true);
    type('#se-category-2', '10');
    type('#se-category-8', '20');
    await settle();
    expect(el.querySelector('tr[data-category="2"] .sg-total')!.textContent).toContain('85%');
    expect(el.querySelector('tr[data-category="1"] .sg-total')!.textContent).toContain('75%');
    // Switched off in Master → Payments: nothing added, and the row says so.
    expect(el.querySelector('tr[data-category="8"] .sg-total')!.textContent).toContain('75%');
    expect(el.querySelector('tr[data-category="8"] .sg-off')!.textContent).toContain('Master → Payments');
    expect(el.querySelector('[data-tab="grading"]')!.textContent).toContain('by category');

    type('#se-try-bill', '40000');
    await settle();
    expect(el.querySelector('#se-try-out')!.textContent).toContain('75% of ₹40,000 = ₹30,000');
    const select = el.querySelector('#se-try-category') as HTMLSelectElement;
    select.selectedIndex = [...select.options].findIndex((o) => o.textContent!.includes('Woman-owned'));
    select.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelector('#se-try-out')!.textContent).toContain('85% of ₹40,000 = ₹34,000');

    type('#se-category-1', '120');
    await settle();
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    expect(el.textContent).toContain('special category is 0 to 100');
    type('#se-category-1', '');
    await settle();
    (el.querySelector('#se-save') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body.grading.categoryAdditional).toEqual([{ category: 2, additionalPercent: 10 }, { category: 8, additionalPercent: 20 }]);
    put.flush({ message: 'Scheme saved.' });
    await settle();
    // By enterprise size it is offered too.
    (el.querySelector('[data-grading="Size"]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('#se-category-extra')).not.toBeNull();
  });

  it('sums up the additional share by special category only when one is entered', () => {
    const grading = { mode: 'Size' as const, rows: [{ key: 'Micro', sharePercent: 75, maxAmount: 300000 }] };
    expect(gradingSummary(grading, [])).toEqual(['Micro: 75% up to ₹3,00,000']);
    expect(gradingSummary({ ...grading, categoryAdditional: [{ category: 2, additionalPercent: 10 }] }, [])[1]).toBe('+ up to 10% for special categories');
  });

  it('reads and writes the date limits', () => {
    expect(formatBound(parseBound('days:30'))).toBe('days:30');
    expect(formatBound(parseBound('date:2026-01-01'))).toBe('date:2026-01-01');
    expect(formatBound(parseBound(null))).toBeNull();
  });
});

/** 2026-11-20: the built-in Financial Assistance scheme (FA) opens after certification levels only. */
describe('SchemeEditorPage: Financial Assistance', () => {
  it('offers levels only, with a note on the dashboard card', async () => {
    await TestBed.configureTestingModule({
      imports: [SchemeEditorPage],
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ code: 'FA' }) } } },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(SchemeEditorPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    await fixture.whenStable();
    http.expectOne('/api/staff/settings/schemes').flush({ schemes: [], templates: ['FA', 'TU'], sizes: ['Micro', 'Small', 'Medium'], levels: [{ code: 'Bronze', name: 'Bronze' }] });
    http.expectOne('/api/staff/settings/schemes/FA').flush({
      code: 'FA', name: 'Financial Assistance', active: true, orderNo: 1, card: { title: 'Financial Assistance', icon: 'rupee' },
      activation: { mode: 'Levels', levels: ['Bronze'] }, grading: { mode: 'Level', rows: [{ key: 'Bronze', sharePercent: 75, maxAmount: 50000 }], sizeAdditional: [{ size: 'Micro', additionalPercent: 5 }] },
      form: { blocks: { disclaimer: true, instructions: true, unitConfirm: true, bankAccount: true, declaration: true }, sections: [], rules: [] },
      verification: { flow: 'Desktop', correctionRounds: 2, correctionDays: 30, autoAllot: true },
    });
    await new Promise((r) => setTimeout(r));
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-mode="Registration"]')).toBeNull();
    expect(el.querySelector('[data-mode="Handholding"]')).toBeNull();
    expect(el.querySelector('[data-level="Bronze"]')).not.toBeNull();
    expect(el.querySelector('#se-fa-note')!.textContent).toContain('dashboard card');
    // 2026-12-29: this scheme already has an extra by size: its box stays, so it is seen and can be emptied.
    (el.querySelector('[data-tab="grading"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('#se-size-extra')).not.toBeNull();
    http.expectOne('/api/staff/fees/subsidy-switches').flush({ ready: true, off: [] });
    http.verify();
  });
});
