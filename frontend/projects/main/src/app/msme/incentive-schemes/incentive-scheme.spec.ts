import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BenefitPayment } from '../benefits/benefits.api';
import { IncentiveSchemePage } from './incentive-scheme';
import { SchemeApplication, SchemePage } from './incentive-schemes.api';
import { claimOf, dateBound, indiaToday, eligibleOf } from './incentive-schemes.api';

const URL = '/api/msme/incentive-schemes/TU_DIRECT';

function page(application: Partial<SchemeApplication> | null = null, more: Partial<SchemePage> = {}): SchemePage {
  return {
    scheme: {
      code: 'TU_DIRECT', name: 'Technology Upgradation (direct)',
      card: { title: 'Technology Upgradation', highlight: 'Support of upto Rs. 3,00,000/-', details: null, icon: 'zap' },
      blocks: { disclaimer: true, instructions: true, unitConfirm: true, bankAccount: true, declaration: true },
      sections: [{
        key: 'technologies', title: 'Technologies', repeating: true, minItems: 1, maxItems: 3,
        pick: { kind: 'Technologies', label: 'Technology', noRepeat: true },
        fields: [
          { key: 'manufacturer', label: 'Name of Manufacturer', type: 'text', required: true, maxLength: 500 },
          { key: 'purchased_on', label: 'Date of Purchase', type: 'date', required: true, dateMin: 'certified', dateMax: 'today' },
          { key: 'amount_paid', label: 'Amount Paid', type: 'amount', required: true, isClaim: true },
          { key: 'invoice_copy', label: 'Copy of Invoice', type: 'document', required: true, maxFiles: 1 },
        ],
      }],
      rules: [],
      grading: { mode: 'Size', rows: [{ key: 'Micro', sharePercent: 80, maxAmount: 300000 }] },
      activationMode: 'Levels', activationLevels: ['Bronze', 'Silver', 'Gold'], correctionRounds: 2, correctionDays: 30,
    },
    unit: { ZedId: 'ZEDMSME000001', EnterpriseName: 'Acme Castings', EnterpriseType: 'Micro', UdyogAadharNo: 'UDYAM-UP-29-0003915' },
    window: { level: 'Bronze', certRef: 'B-1', openedOn: '2026-11-01', grade: { sharePercent: 80, maxAmount: 300000 } },
    state: 'open', note: null, canApply: true, message: null,
    application: application ? {
      id: 101, status: 'Draft', level: 'Bronze', answers: { sections: {} }, checks: [], claimAmount: 0, eligibleAmount: 0, approvedAmount: null,
      sharePercent: null, maxAmount: null, correctionRound: null, correctionDueOn: null, correctionOpen: false, submittedOn: null, decidedOn: null,
      reason: null, holdReason: null, account: null, ...application,
    } : null,
    picks: { technologies: [{ code: 'T1', name: 'Solar rooftop', description: null }, { code: 'T2', name: 'LED lighting', description: null }] },
    history: [],
    ...more,
  };
}

const item = (pick: string, amount: string) => ({
  pick, pickName: pick === 'T1' ? 'Solar rooftop' : 'LED lighting', saved: true,
  values: { manufacturer: 'Acme', purchased_on: '2026-11-05', amount_paid: amount, invoice_copy: '["20261105101010000abcdef01.pdf"]' },
});

describe('IncentiveSchemePage', () => {
  let fixture: ComponentFixture<IncentiveSchemePage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  type Page = {
    next(): Promise<void>;
    go(i: number): Promise<void>;
    consent: { set(v: boolean): void };
    unitConfirmed: { set(v: boolean): void };
    declaration: { set(v: boolean): void };
    setPick(v: string): void;
    setValue(k: string, v: string | null): void;
    setAccount(k: string, v: string): void;
    setCheque(v: string | null): void;
    claim(): number;
    eligible(): number;
  };
  const p = () => fixture.componentInstance as unknown as Page;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  /** GET api/msme/benefits: the unit's payments (of every scheme). */
  let payments: BenefitPayment[] = [];
  afterEach(() => { payments = []; });

  async function open(reply: SchemePage) {
    fixture = TestBed.createComponent(IncentiveSchemePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(URL).flush(reply);
    http.expectOne('/api/msme/benefits').flush({ payments, running: [], rewards: [] });
    await settle();
  }

  const button = (id: string) => el.querySelector(`#${id}`) as HTMLButtonElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [IncentiveSchemePage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ code: 'TU_DIRECT' }) } } }],
    }).compileComponents();
    window.scrollTo = () => undefined;
  });

  afterEach(() => http?.verify());

  it('works out the claim, the eligible amount and the date bounds as the server does', () => {
    const sections = page().scheme.sections;
    expect(claimOf(sections, { sections: { technologies: [item('T1', '300000.75'), item('T2', '200000'), { ...item('T2', '5'), saved: false }] } })).toBe(500000.75);
    expect(eligibleOf(500000.75, { sharePercent: 80, maxAmount: 300000 })).toBe(300000);
    expect(eligibleOf(1000.9, { sharePercent: 75, maxAmount: 50000 })).toBe(750);
    expect(dateBound('certified', '2026-11-01', false)).toBe('2026-11-01');
    expect(dateBound('days:10', null, false, new Date(2026, 10, 20))).toBe('2026-11-10');
    expect(dateBound('date:2020-01-31', null, true)).toBe('2020-01-31');
    // 2026-12-29: the day of the registration in ZED; where the rule does not apply, as before.
    expect(dateBound('registered', '2026-11-01', false, undefined, '2026-01-05')).toBe('2026-01-05');
    // Today is India's, whatever the computer's time zone.
    expect(dateBound('today', null, true, indiaToday(Date.UTC(2026, 0, 4, 19, 0)))).toBe('2026-01-05');
    expect(dateBound('registered', null, false, undefined, null)).toBe('1990-01-01');
  });

  // 2026-12-29 (the user, rule 19: limit the dates while the form is being filled): from the registration in ZED to today.
  it('offers the days from the registration to today and says so at the field as soon as a typed date is outside them', async () => {
    const base = page();
    const section = base.scheme.sections[0];
    const scheme = { ...base.scheme, blocks: { ...base.scheme.blocks, disclaimer: false, instructions: false, unitConfirm: false, bankAccount: false },
      sections: [{ ...section, repeating: false, pick: null, fields: section.fields.map((f) => (f.key === 'purchased_on' ? { ...f, dateMin: 'registered' } : f)) }] };
    const saved = { id: 101, answers: { sections: { technologies: [item('T1', '240000')] } } } as unknown as Partial<SchemeApplication>;
    await open(page(saved, { scheme, registeredOn: '2026-01-05' }));
    const kinds = (p() as unknown as { steps(): { kind: string }[] }).steps().map((x) => x.kind);
    // The final submit asks the declaration only.
    await p().go(kinds.indexOf('summary'));
    await settle();
    expect([...el.querySelectorAll('.isr-confirm input[type="checkbox"]')].map((x) => x.id)).toEqual(['isDeclaration']);
    await p().go(kinds.indexOf('section'));
    await settle();
    const date = el.querySelector('input[type="date"]') as HTMLInputElement;
    expect([date.min, date.max]).toEqual(['2026-01-05', dateBound('today', null, true)]);
    const field = date.closest('zed-scheme-field')!;
    expect(field.textContent).toContain('From your ZED registration date (05 Jan 2026) to today');
    expect(el.textContent!.match(/From your ZED registration date/g)!.length).toBe(1);
    const problem = async (value: string) => {
      date.value = value;
      date.dispatchEvent(new Event('input'));
      await settle();
      return field.querySelector('[role="alert"]')?.textContent?.trim() ?? '';
    };
    const tomorrow = indiaToday();
    tomorrow.setDate(tomorrow.getDate() + 1);
    const message = 'Please choose a date from your ZED registration date (05 Jan 2026) to today.';
    expect(await problem('2026-01-04')).toBe(message);
    expect(await problem('2026-01-05')).toBe('');
    expect(await problem(dateBound('today', null, true, tomorrow))).toBe(message);
    expect(await problem(date.max)).toBe('');
    expect(await problem('0002-01-05')).toBe(''); // the year is still being typed
  });

  it('walks the sections: disclaimer, instructions, unit, the items, the bank account and the review, then submits', async () => {
    await open(page());
    // The scheme's disclaimer from the Texts (the schemes' common one inside, until the Admin writes one).
    expect(el.querySelector('[data-key="msme.scheme.disclaimer"] [data-key="msme.schemes.disclaimer"]')).not.toBeNull();
    expect(button('isNext').disabled).toBe(true);
    // 2026-12-16: every other section stays shut until the disclaimer is accepted.
    expect([...el.querySelectorAll<HTMLButtonElement>('.isw-sec')].slice(1).every((b) => b.disabled)).toBe(true);
    p().consent.set(true);
    await settle();
    button('isNext').click();
    await settle();
    expect(el.querySelector('[data-key="msme.scheme.instructions"]')).not.toBeNull();
    button('isNext').click();
    await settle();
    // The unit: its name, level and contact; no tick here (it is on the review).
    expect(el.textContent).toContain('Acme Castings');
    expect(el.textContent).toContain('Bronze');
    expect(el.querySelector('#isUnitConfirm')).toBeNull();
    button('isNext').click();
    await settle();
    // The first section starts the application (the draft) and opens the first item.
    http.expectOne({ method: 'POST', url: `${URL}/draft` }).flush(page({}));
    await settle();
    expect(el.querySelector('#isEditor')).not.toBeNull();
    const pick = el.querySelector('#isPick') as HTMLSelectElement;
    expect([...pick.options].map((o) => o.textContent)).toEqual(['-Select-', 'Solar rooftop', 'LED lighting']);
    expect((el.querySelector('#isf-technologies-0-purchased_on') as HTMLInputElement).min).toBe('2026-11-01');
    expect(el.textContent).toContain('PDF / JPG / PNG ≤ 5 MB');

    p().setPick('T1');
    p().setValue('manufacturer', 'Acme');
    p().setValue('purchased_on', '2026-11-05');
    p().setValue('amount_paid', '240000');
    p().setValue('invoice_copy', '["20261105101010000abcdef01.pdf"]');
    await settle();
    // The live claim box.
    expect(p().claim()).toBe(240000);
    expect(el.querySelector('#isClaim')!.textContent).toContain('1,92,000.00');
    button('isSaveItem').click();
    await settle();
    const save = http.expectOne({ method: 'PUT', url: `${URL}/sections/technologies/items/0` });
    expect(save.request.body.pick).toBe('T1');
    expect(save.request.body.values.amount_paid).toBe('240000');
    save.flush(page({ answers: { sections: { technologies: [item('T1', '240000')] } } }));
    await settle();
    // Saved: a row of the entries' table; the side pane lists sections only.
    const row = el.querySelector('.isw-body .isr-table tbody tr')!.textContent!;
    expect(row).toContain('Solar rooftop');
    expect(row).toContain('2,40,000.00');
    expect(el.querySelector('.isw-nav')!.textContent).not.toContain('Solar rooftop');
    button('isAddMore').click();
    await settle();
    expect([...(el.querySelector('#isPick') as HTMLSelectElement).options].map((o) => o.textContent)).toEqual(['-Select-', 'LED lighting']);
    (el.querySelector('.isw-foot .fa-btn-soft') as HTMLButtonElement).click();
    await settle();

    button('isNext').click();
    await settle();
    expect(el.querySelector('#isAccount')).not.toBeNull();
    // The bank account is checked before going on.
    button('isNext').click();
    await settle();
    expect(el.querySelector('zed-alert-dialog')!.textContent).toContain('Please enter the account details.');
    for (const [k, v] of [['accountNo', '123456789012'], ['confirmAccountNo', '123456789012'], ['ifscCode', 'sbin0001234'], ['branchAddress', 'MG Road'], ['bankName', 'SBI']])
      p().setAccount(k, v);
    p().setCheque('["20261105101010000abcdef02.pdf"]');
    button('isNext').click();
    await settle();
    // 2026-12-18: the account is kept with the draft (asked again on every visit before).
    const bank = http.expectOne({ method: 'PUT', url: `${URL}/bank` });
    expect(bank.request.body).toEqual({
      account: { accountNo: '123456789012', confirmAccountNo: '123456789012', ifscCode: 'SBIN0001234', branchAddress: 'MG Road', bankName: 'SBI' },
      cheque: ['20261105101010000abcdef02.pdf'],
    });
    bank.flush(page({ answers: { sections: { technologies: [item('T1', '240000')], _bank: [{ saved: true, values: { cheque: '["20261105101010000abcdef02.pdf"]' } }] } },
      account: { accountNo: '123456789012', ifscCode: 'SBIN0001234', branchAddress: 'MG Road', bankName: 'SBI' } }));
    await settle();

    // The review: the tables, both ticks, Submit only when both are ticked.
    expect(el.querySelector('#isMissing')).toBeNull();
    expect(el.querySelector('.isw-body .isr-table')!.textContent).toContain('Solar rooftop');
    expect(el.querySelector('[data-key="msme.scheme.declaration"]')).not.toBeNull();
    expect(button('isSubmit').disabled).toBe(true);
    p().declaration.set(true);
    await settle();
    expect(button('isSubmit').disabled).toBe(true);
    p().unitConfirmed.set(true);
    await settle();
    button('isSubmit').click();
    await settle();
    const submit = http.expectOne({ method: 'POST', url: `${URL}/submit` });
    expect(submit.request.body).toEqual({
      account: { accountNo: '123456789012', confirmAccountNo: '123456789012', ifscCode: 'SBIN0001234', branchAddress: 'MG Road', bankName: 'SBI' },
      cheque: ['20261105101010000abcdef02.pdf'], unitConfirmed: true, declaration: true,
    });
    submit.flush(page({ status: 'Submitted', claimAmount: 240000, eligibleAmount: 192000, sharePercent: 80, maxAmount: 300000,
      answers: { sections: { technologies: [item('T1', '240000')] } } }, { state: 'progress', canApply: false }));
    await settle();
    // The status tracker after submission.
    expect(el.querySelector('#isStatus')!.textContent).toContain('Submitted');
    expect([...el.querySelectorAll('.st-label')].map((l) => l.textContent)).toEqual(['Submitted', 'Desktop verification', 'Correction', 'Agency QC', 'Approved', 'Paid']);
    expect(el.querySelector('.st-now .st-label')!.textContent).toBe('Desktop verification');
  });

  it('in a correction round shows the answers found not valid with the remarks and edits only those', async () => {
    await open(page({
      status: 'Correction', correctionRound: 1, correctionDueOn: '2026-12-05', correctionOpen: true, sharePercent: 80, maxAmount: 300000,
      answers: { sections: { technologies: [item('T1', '100000')] } },
      checks: [{ path: 'technologies/0/amount_paid', remarks: 'The invoice says 90,000.' }],
    }, { state: 'progress', canApply: false }));
    expect(el.querySelector('#isCorrection')!.textContent).toContain('05-12-2026');
    const fix = el.querySelector('.is-fix') as HTMLElement;
    expect(fix.querySelector('.isf-flag')!.textContent).toContain('The invoice says 90,000.');
    expect((fix.querySelector('#isf-technologies-0-amount_paid') as HTMLInputElement).disabled).toBe(false);
    expect((fix.querySelector('#isf-technologies-0-manufacturer') as HTMLInputElement).disabled).toBe(true);

    const amount = fix.querySelector('#isf-technologies-0-amount_paid') as HTMLInputElement;
    amount.value = '90000';
    amount.dispatchEvent(new Event('input'));
    (fix.querySelector('.is-editor-actions button') as HTMLButtonElement).click();
    await settle();
    const save = http.expectOne({ method: 'PUT', url: `${URL}/sections/technologies/items/0` });
    expect(save.request.body.values.amount_paid).toBe('90000');
    save.flush(page({ status: 'Correction', correctionDueOn: '2026-12-05', correctionOpen: true,
      answers: { sections: { technologies: [item('T1', '90000')] } }, checks: [{ path: 'technologies/0/amount_paid', remarks: 'The invoice says 90,000.' }] },
    { state: 'progress', canApply: false }));
    await settle();

    button('isSubmitCorrections').click();
    await settle();
    const corr = http.expectOne({ method: 'POST', url: `${URL}/correction` });
    expect(corr.request.body).toEqual({ account: null, cheque: null });
    corr.flush(page({ status: 'Verifying' }, { state: 'progress', canApply: false }));
    await settle();
    expect(el.querySelector('#isStatus')).not.toBeNull();
  });

  // 2026-12-30 (rule 53): the technology may be changed from the list; the whole entry can then be corrected.
  it('changes the technology of an entry with something not valid, and only of that one', async () => {
    const flagged = {
      status: 'Correction' as const, correctionRound: 1, correctionDueOn: '2026-12-05', correctionOpen: true,
      answers: { sections: { technologies: [item('T1', '100000')] } },
      checks: [{ path: 'technologies/0/pick', remarks: 'The bill is for lights.' }],
      pickChanges: [{ item: 'technologies/0', submitted: 'T1' }],
    };
    await open(page(flagged, { state: 'progress', canApply: false }));
    const fix = el.querySelector('.is-fix') as HTMLElement;
    expect(fix.textContent).toContain('The bill is for lights.');
    const maker = () => el.querySelector('#isf-technologies-0-manufacturer') as HTMLInputElement;
    expect(maker().disabled).toBe(true);
    const pick = fix.querySelector('select[id^=isFixPick]') as HTMLSelectElement;
    expect([...pick.options].map((o) => o.value)).toEqual(['T1', 'T2']);
    pick.value = 'T2';
    pick.dispatchEvent(new Event('change'));
    await settle();
    expect(maker().disabled).toBe(false);
    maker().value = 'Bright LED';
    maker().dispatchEvent(new Event('input'));

    button('isSubmitCorrections').click();
    await settle();
    const save = http.expectOne({ method: 'PUT', url: `${URL}/sections/technologies/items/0` });
    expect(save.request.body.pick).toBe('T2');
    expect(save.request.body.values.manufacturer).toBe('Bright LED');
    save.flush(page(flagged, { state: 'progress', canApply: false }));
    await settle();
    http.expectOne({ method: 'POST', url: `${URL}/correction` }).flush(page({ status: 'Verifying' }, { state: 'progress', canApply: false }));
    await settle();

  });

  // 2026-12-13 (code review): a fixed answer not saved with its own Save is saved by Submit corrections, and saving one item
  // keeps the other items' unsaved edits.
  it('saves the unsaved fixes before Submit corrections and keeps the other items edits when one is saved', async () => {
    const flagged = {
      status: 'Correction' as const, correctionRound: 1, correctionDueOn: '2026-12-05', correctionOpen: true,
      answers: { sections: { technologies: [item('T1', '100000'), item('T2', '50000')] } },
      checks: [{ path: 'technologies/0/amount_paid', remarks: 'A' }, { path: 'technologies/1/amount_paid', remarks: 'B' }],
    };
    await open(page(flagged, { state: 'progress', canApply: false }));
    const input = (i: number) => el.querySelector(`#isf-technologies-${i}-amount_paid`) as HTMLInputElement;
    for (const [i, v] of [[0, '90000'], [1, '45000']] as const) {
      input(i).value = v;
      input(i).dispatchEvent(new Event('input'));
    }
    (el.querySelectorAll('.is-fix')[0].querySelector('.is-editor-actions button') as HTMLButtonElement).click();
    await settle();
    http.expectOne({ method: 'PUT', url: `${URL}/sections/technologies/items/0` }).flush(page(
      { ...flagged, answers: { sections: { technologies: [item('T1', '90000'), item('T2', '50000')] } } }, { state: 'progress', canApply: false }));
    await settle();
    expect(input(1).value).toBe('45000');

    button('isSubmitCorrections').click();
    await settle();
    const save = http.expectOne({ method: 'PUT', url: `${URL}/sections/technologies/items/1` });
    expect(save.request.body.values.amount_paid).toBe('45000');
    save.flush(page({ ...flagged, answers: { sections: { technologies: [item('T1', '90000'), item('T2', '45000')] } } }, { state: 'progress', canApply: false }));
    await settle();
    http.expectOne({ method: 'POST', url: `${URL}/correction` }).flush(page({ status: 'Verifying' }, { state: 'progress', canApply: false }));
    await settle();
  });

  // 2026-12-29 (old-versus-new rules, row 10): the scheme's payments at every level, also while a new claim is made.
  it('shows what the scheme paid at each level, not the other schemes', async () => {
    const pay = (key: string, code: string, level: string): BenefitPayment =>
      ({ key, code, scheme: code, level, category: 'Solar rooftop', paidOn: '2026-11-20', reference: `UTR-${key}`, amount: 31000, approved: 250000 });
    payments = [pay('1', 'tu_direct', 'Bronze'), pay('2', 'TU_DIRECT', 'Silver'), pay('3', 'FA', 'Silver')];
    await open(page({ status: 'Paid' }, { state: 'availed', canApply: false }));
    const text = el.querySelector('#isPaid')!.textContent!;
    for (const v of ['2 payments', 'UTR-1', 'UTR-2', '20\u00a0Nov\u00a02026', 'Approved ₹\u00a02,50,000']) expect(text).toContain(v);
    expect(text).not.toContain('UTR-3');
    expect(text).not.toContain('No benefit received at');
    fixture.destroy();
    await open(page());
    expect(el.querySelector('#isPaid')).not.toBeNull();
    fixture.destroy();
    payments = [];
    await open(page());
    expect(el.querySelector('#isPaid')).toBeNull();
  });

  it('after a rejection shows the reason and applies again', async () => {
    await open(page({ status: 'Rejected', reason: 'Invoice before the certification.' }, {
      history: [{ id: 90, date: '2026-10-01', status: 'Rejected', level: 'Bronze', amount: 1000, reason: 'Duplicate' }],
    }));
    expect(el.querySelector('#isRejected')!.textContent).toContain('Invoice before the certification.');
    expect(el.querySelector('#isHistory')!.textContent).toContain('Duplicate');
    button('isApplyAgain').click();
    await settle();
    http.expectOne({ method: 'POST', url: `${URL}/draft` }).flush(page({}));
    await settle();
    expect(el.querySelector('[data-key="msme.scheme.disclaimer"]')).not.toBeNull();
  });

  it('says why a locked scheme cannot be applied for', async () => {
    await open(page(null, { state: 'locked', note: 'notCertified', canApply: false, window: null, message: 'This scheme opens after Bronze, Silver, Gold certification.' }));
    expect(el.querySelector('#isMessage')!.textContent).toContain('Opens after Bronze, Silver, Gold certification');
    expect(el.querySelector('zed-step-tracker')).toBeNull();
  });

  // 2026-11-20: each scheme shows its own disclaimer, instructions and declaration (the global Texts when it has none).
  it("shows the scheme's own texts with their line breaks", async () => {
    const base = page();
    await open({ ...base, scheme: { ...base.scheme, disclaimer: 'TU clause 1\nTU clause 2', instructions: 'Keep the invoice ready.', declaration: 'We declare.' } });
    const disclaimer = el.querySelector('#isDisclaimerText') as HTMLElement;
    expect(disclaimer.textContent).toBe('TU clause 1\nTU clause 2');
    expect(disclaimer.classList).toContain('is-scheme-text');
    expect(el.querySelector('[data-key="msme.scheme.disclaimer"]')).toBeNull();
    p().consent.set(true);
    await p().next();
    await settle();
    expect(el.querySelector('#isInstructionsText')!.textContent).toBe('Keep the invoice ready.');
  });

  // 2026-12-16 (FA flow review): a numbered disclaimer reads as a list; the claim card says what can be claimed before an amount.
  it('shows a numbered disclaimer as a list and the claim card before any amount', async () => {
    const base = page();
    await open({ ...base, scheme: { ...base.scheme, disclaimer: 'Read this.\n1. First clause.\n2. Second clause:\n   a. sub one\n   b. sub two' } });
    const d = el.querySelector('#isDisclaimerText') as HTMLElement;
    expect(d.classList).not.toContain('is-scheme-text');
    expect(d.querySelector('.is-lead')!.textContent).toBe('Read this.');
    expect([...d.querySelectorAll(':scope > ol > li')].map((li) => li.getAttribute('data-n'))).toEqual(['1', '2']);
    expect([...d.querySelectorAll('ol[type="a"] > li')].map((li) => li.textContent)).toEqual(['sub one', 'sub two']);
    const claim = el.querySelector('#isClaim')!.textContent!;
    expect(claim).toContain('Up to ₹\u00a03,00,000');
    expect(claim).not.toContain('0.00');
    expect(el.querySelector('.isw-nav .is-now')!.textContent).toContain('Disclaimer');
  });

  // 2026-12-16 (one screen with a side pane): opening another section saves the open item's changes first; the review lists
  // the sections still to complete and keeps Submit off.
  // 2026-12-18 (user: "it is still showing disclaimer instruction every time"): a draft opens on its first section to fill.
  it('opens a draft on its first section still to fill, the disclaimer, instructions and unit counted as read', async () => {
    await open(page({ answers: { sections: { technologies: [item('T1', '1000')] } } }));
    expect(el.querySelector('#isPanelTitle')!.textContent).toContain('Account details of reimbursement');
    expect(el.querySelector('.isw-nav-head .fa-chip')!.textContent).toContain('4 of 5 done');
    await p().go(0);
    await settle();
    expect((el.querySelector('#isConsent') as HTMLInputElement).disabled).toBe(true);

    // The account saved with the draft counts as filled: the review, nothing missing.
    await open(page({ answers: { sections: { technologies: [item('T1', '1000')], _bank: [{ saved: true, values: { cheque: '["20261105101010000abcdef02.pdf"]' } }] } },
      account: { accountNo: '123456789012', ifscCode: 'SBIN0001234', branchAddress: 'MG Road', bankName: 'SBI' } }));
    expect(el.querySelector('#isPanelTitle')!.textContent).toContain('Review & submit');
    expect(el.querySelector('#isMissing')).toBeNull();
    expect(el.querySelector('.isw-body')!.textContent).toContain('SBIN0001234');
  });

  it('saves the open item when another section opens and lists what is missing on the review', async () => {
    await open(page({}));
    await p().go(3);
    await settle();
    p().setPick('T1');
    p().setValue('manufacturer', 'Acme');
    p().setValue('purchased_on', '2026-11-05');
    p().setValue('amount_paid', '1000');
    p().setValue('invoice_copy', '["20261105101010000abcdef01.pdf"]');
    await settle();
    void p().go(4);
    await settle();
    http.expectOne({ method: 'PUT', url: `${URL}/sections/technologies/items/0` }).flush(page({ answers: { sections: { technologies: [item('T1', '1000')] } } }));
    await settle();
    expect(el.querySelector('#isAccount')).not.toBeNull();
    await p().go(5);
    await settle();
    expect(el.querySelector('#isMissing')!.textContent).toContain('Bank account');
    expect(button('isSubmit').disabled).toBe(true);
    expect(el.querySelector('.isw-body .isr-table')!.textContent).toContain('Acme');
  });

  // 2026-12-16 (FA: up to 5 certificates): an expenditure picks which saved certificate it copies from.
  it('lets an item choose the saved entry its copies come from', async () => {
    const base = page({});
    const cert = (name: string, agency: string) => ({ saved: true, values: { name, agency } });
    const scheme = { ...base.scheme, sections: [
      { key: 'certificate', title: 'Certificates', repeating: true, minItems: 1, maxItems: 5, pick: null, fields: [
        { key: 'name', label: 'Name', type: 'text' as const, required: true }, { key: 'agency', label: 'Agency', type: 'text' as const, required: true }] },
      { key: 'expenditure', title: 'Expenditure', repeating: true, minItems: 1, maxItems: 6, pick: null, fields: [
        { key: 'name_copy', label: 'Name of Certificate', type: 'copy' as const, required: false, copyOf: 'certificate.name' },
        { key: 'agency_copy', label: 'Agency', type: 'copy' as const, required: false, copyOf: 'certificate.agency' },
        { key: 'invoice', label: 'Invoice', type: 'text' as const, required: true }] },
    ] };
    await open({ ...base, scheme, application: { ...base.application!, answers: { sections: { certificate: [cert('ISO 9001', 'BV'), cert('BIS', 'BIS India')] } } } });
    await p().go(4);
    await settle();
    const opts = [...el.querySelectorAll('.isl-opt')].map((o) => `${o.querySelector('b')!.textContent} | ${o.querySelector('small')!.textContent}`);
    expect(opts).toEqual(['1. ISO 9001 | BV', '2. BIS | BIS India']);
    // The agency is shown on the choice, not as a field of its own.
    expect(el.querySelector('#isf-expenditure-0-agency_copy')).toBeNull();
    p().setValue('invoice', 'INV-1');
    (el.querySelectorAll('.isl-opt input')[1] as HTMLInputElement).dispatchEvent(new Event('change'));
    await settle();
    button('isSaveItem').click();
    await settle();
    const save = http.expectOne({ method: 'PUT', url: `${URL}/sections/expenditure/items/0` });
    expect(save.request.body.values.name_copy).toBe('BIS');
    save.flush(page({}));
    await settle();
  });

  it('words a hold for the applicant, never the staff reason', async () => {
    await open(page({ status: 'OnHold', holdKind: 'suspended', holdReason: 'Your certificate is suspended; the ZED team will resume or close the application.' },
      { state: 'onhold', canApply: false }));
    const hold = el.querySelector('#isHold')!.textContent!;
    expect(hold).toContain('Your certificate is suspended; the ZED team will resume or close the application.');
    expect(hold).not.toContain('was Verifying');
  });

  it('words the new locked reasons', async () => {
    await open(page(null, { state: 'locked', note: 'legacyInProgress', canApply: false, window: null, message: null }));
    expect(el.querySelector('#isMessage')!.textContent).toContain('earlier application for this benefit is still in progress');
  });
});
