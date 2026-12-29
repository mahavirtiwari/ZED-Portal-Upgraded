import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SchemeVerifyPage } from './scheme-verify';

describe('SchemeVerifyPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let el: HTMLElement;

  const text = (b: Element) => b.textContent!.replace(/\s+/g, ' ').trim();
  const button = (start: string) => [...el.querySelectorAll('button')].find((b) => text(b).startsWith(start)) as HTMLButtonElement;

  function detail(opts: { status?: string; docCheck?: { status: 'Yes' | 'No'; remarks: string | null } | null; accepted?: boolean; round?: number; bank?: boolean } = {}) {
    const status = opts.status ?? 'Verifying';
    const open = status === 'Verifying' && opts.accepted !== false;
    return {
      application: {
        id: 900, zedId: 'ZEDMSME000020', unitName: 'Acme Castings', unitAddress: 'Plot 4, Kanpur', schemeCode: 'TU_DIRECT', schemeName: 'Technology Upgradation (direct)',
        level: 'Bronze', levelName: 'Bronze', certNo: 'B-1', status, claimAmount: 70000, eligibleAmount: null, approvedAmount: null, correctionRound: opts.round ?? 0,
        correctionRounds: 2, correctionDays: 30, correctionDueOn: null, submittedOn: '2026-11-18T10:00:00', decidedOn: null, holdReason: null,
        agency: { userId: 'AG1', name: 'Agency One' }, assessor: { userId: 'DA1', name: 'Assessor One' }, assessorAcceptedOn: open ? '2026-11-19T10:00:00' : null,
        allotmentType: 'RoundRobin', reasonForRejection: null, agencyRemarks: null, accountNo: '123456789012', ifscCode: 'SBIN0001234', branchAddress: 'Kanpur', bankName: 'SBI',
      },
      sections: [{
        key: 'technologies', title: 'Technologies', repeating: true,
        items: [{
          index: 0, pick: 'T1', pickName: 'Solar panels', fields: [
            { key: 'amount_paid', label: 'Amount Paid', type: 'amount', value: '70000', files: [], path: 'technologies/0/amount_paid', isClaim: true,
              check: { status: 'Yes', remarks: null, round: 0, by: 'DA1', on: '2026-11-19T10:00:00' } },
            { key: 'invoice_copy', label: 'Copy of Invoice', type: 'document', value: null, path: 'technologies/0/invoice_copy', isClaim: false,
              files: [{ name: 'a.pdf', url: '/api/staff/scheme-verification/assessor/900/files/a.pdf', isPdf: true }], check: opts.docCheck ?? null },
            { key: 'supplier', label: 'Agency/Supplier', type: 'text', value: 'Sun Ltd', files: [], path: null, isClaim: false, check: null },
          ],
        }],
      }, ...(opts.bank ? [{
        key: '_bank', title: 'Bank', repeating: false,
        items: [{ index: 0, pick: null, pickName: null, fields: [
          { key: 'account', label: 'Bank account details', type: 'text', value: '123456789012, SBIN0001234, SBI, Kanpur', files: [], path: '_bank/0/account', isClaim: false, check: null },
        ] }],
      }] : [])],
      totals: { claimed: 70000, verified: 70000, eligible: 56000, sharePercent: 80, maxAmount: 300000 },
      history: [],
      actions: {
        allot: false, hold: false, respond: false, qc: false, accept: status === 'WithAssessor', check: open, correction: false, reject: open, recommend: false,
        roundsLeft: 2 - (opts.round ?? 0), checked: opts.docCheck ? 2 : 1, checkable: 2, notValid: opts.docCheck?.status === 'No' ? 1 : 0,
        correctionRejects: (opts.round ?? 0) >= 2 && opts.docCheck?.status === 'No',
      },
    };
  }

  async function settle() {
    harness.detectChanges();
    await new Promise((r) => setTimeout(r));
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  async function open() {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'verification/:id', component: SchemeVerifyPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/verification/900', SchemeVerifyPage);
    el = harness.routeNativeElement!;
    await settle();
  }

  afterEach(() => http.verify());

  it('shows each answer and document with its check, the document link and the totals', async () => {
    await open();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail());
    await settle();

    expect(el.textContent).toContain('Solar panels');
    expect(el.querySelector('a[href="/api/staff/scheme-verification/assessor/900/files/a.pdf"]')).not.toBeNull();
    expect(text(el.querySelector('[data-total="claimed"]')!)).toBe('Rs. 70,000');
    expect(text(el.querySelector('[data-total="eligible"]')!)).toBe('Rs. 56,000');
    expect(text(el.querySelector('[data-progress]')!)).toContain('Checked 1 of 2 · not valid 0');
    // A field the scheme does not check has no Valid / Not valid choice.
    expect(el.querySelectorAll('input[type="radio"]').length).toBe(4);
    expect(button('Recommend').disabled).toBe(true);
    expect(button('Send for correction (round 1 of 2)').disabled).toBe(true);
  });

  it('shows at the bill number where else the bill was used, without stopping the check', async () => {
    await open();
    const d = detail({ docCheck: { status: 'Yes', remarks: null } });
    const fields = d.sections[0].items[0].fields as unknown as Record<string, unknown>[];
    fields.push({ key: 'invoice_no', label: 'Invoice/Bill No.', type: 'text', value: 'INV-7', files: [], path: null, isClaim: false, check: null,
      usedIn: [{ applicationId: 41, certificateNo: 'QMS-9', billDate: '2026-11-05', amount: 40000 }, { applicationId: 12, certificateNo: 'QMS-1', billDate: null, amount: null }] });
    fields.push({ key: 'invoice_date', label: 'Invoice/Bill Date', type: 'date', value: '05-11-2026', files: [], path: null, isClaim: false, check: null, registeredOn: '2026-01-05' });
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(d);
    await settle();

    const notes = [...el.querySelectorAll('zed-bill-used')];
    expect(notes.length).toBe(1);
    expect(text(notes[0].closest('tr')!.previousElementSibling!.querySelector('th')!)).toBe('Invoice/Bill No.');
    expect([...notes[0].querySelectorAll('.bu')].map(text)).toEqual([
      'This bill number was also used in application no. 41 (certificate no. QMS-9).Bill date: 05 Nov 2026Amount: Rs. 40,000',
      'This bill number was also used in application no. 12 (certificate no. QMS-1).',
    ]);
    // 2026-12-29: the registration day at the date; this claim was sent before that rule.
    expect(text(el.querySelector('zed-registered-on')!)).toBe('Unit registered in ZED: 05 Jan 2026Claim sent before the registration date rule');
    // Information only: the choices to check are the same as without it.
    expect(el.querySelectorAll('input[type="radio"]').length).toBe(4);
  });

  it('marks a document not valid with a remark, saves it and sends the application for correction', async () => {
    await open();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail());
    await settle();

    (el.querySelector('input[type="radio"][name="c-technologies/0/invoice_copy"][value="No"]') as HTMLInputElement).click();
    await settle();
    expect(text(el.querySelector('[data-progress]')!)).toContain('Checked 2 of 2 · not valid 1');
    expect(button('Send for correction').disabled).toBe(false);

    // Without the remark nothing is sent.
    button('Send for correction').click();
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please write what is not valid');

    const remark = el.querySelector('input[data-path="technologies/0/invoice_copy"]') as HTMLInputElement;
    remark.value = 'Invoice is not legible';
    remark.dispatchEvent(new Event('input'));
    await settle();
    button('Send for correction').click();
    await settle();
    const save = http.expectOne('/api/staff/scheme-verification/assessor/900/checks');
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ checks: [{ path: 'technologies/0/invoice_copy', status: 'No', remarks: 'Invoice is not legible' }] });
    save.flush({ message: 'Checks saved.' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ docCheck: { status: 'No', remarks: 'Invoice is not legible' } }));
    await settle();

    const dialog = el.querySelector('zed-confirm-dialog')!;
    expect(dialog.textContent).toContain('Round 1 of 2');
    (dialog.querySelector('.cd-ok') as HTMLButtonElement).click();
    await settle();
    const decide = http.expectOne('/api/staff/scheme-verification/assessor/900/decision');
    expect(decide.request.body).toEqual({ decision: 'correction', reason: null, checklist: [] });
    decide.flush({ message: 'Sent to the unit for correction (round 1 of 2).' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ status: 'Correction', docCheck: { status: 'No', remarks: 'Invoice is not legible' } }));
    await settle();
    expect(el.textContent).toContain('Correction with unit');
    expect(el.querySelector('[data-progress]')).toBeNull();
  });

  it('recommends once everything is valid, and rejects with a reason', async () => {
    await open();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ docCheck: { status: 'Yes', remarks: null } }));
    await settle();
    expect(button('Recommend').disabled).toBe(false);
    button('Recommend').click();
    await settle();
    // 2026-12-09: the Admin's incentive officer final submit checklist (Desktop) is ticked before Recommend.
    http.expectOne('/api/staff/submission-checklists/items/incentive-officer-submit?stage=Desktop')
      .flush({ title: 'Incentive verification officer final submit', items: [{ id: 'documents', text: 'I have checked every document.' }] });
    await settle();
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('eligible amount Rs. 56,000');
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('I have checked every document.');
    expect((el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).disabled).toBe(true);
    (el.querySelector('zed-confirm-dialog [data-check="documents"]') as HTMLInputElement).click();
    await settle();
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const recommend = http.expectOne('/api/staff/scheme-verification/assessor/900/decision');
    expect(recommend.request.body).toEqual({ decision: 'recommend', reason: null, checklist: ['documents'] });
    recommend.flush({ message: 'Recommended.' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ docCheck: { status: 'Yes', remarks: null } }));
    await settle();

    button('Reject').click();
    await settle();
    // An empty list (the Admin switched every item off) asks nothing.
    http.expectOne('/api/staff/submission-checklists/items/incentive-officer-submit?stage=Desktop').flush({ title: 'x', items: [] });
    await settle();
    // The reason is required.
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const reason = el.querySelector('zed-confirm-dialog textarea') as HTMLTextAreaElement;
    reason.value = 'Invoices are not genuine';
    reason.dispatchEvent(new Event('input'));
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const decide = http.expectOne('/api/staff/scheme-verification/assessor/900/decision');
    expect(decide.request.body).toEqual({ decision: 'reject', reason: 'Invoices are not genuine', checklist: [] });
    decide.flush({ message: 'Application rejected.' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ status: 'Rejected' }));
    await settle();
  });

  it('with no correction round left, says so on the button and rejects after a confirmation', async () => {
    await open();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ round: 2, docCheck: { status: 'No', remarks: 'Invoice is not legible' } }));
    await settle();
    expect(el.textContent).not.toContain('Send for correction');
    const auto = button('Reject (no correction round left)');
    expect(auto.disabled).toBe(false);
    auto.click();
    await settle();
    const dialog = el.querySelector('zed-confirm-dialog')!;
    expect(dialog.textContent).toContain('Not valid after the last correction round');
    expect(dialog.textContent).toContain('may apply again');
    (dialog.querySelector('.cd-ok') as HTMLButtonElement).click();
    await settle();
    const decide = http.expectOne('/api/staff/scheme-verification/assessor/900/decision');
    expect(decide.request.body).toEqual({ decision: 'correction', reason: null, checklist: [] });
    decide.flush({ message: 'No correction round was left: the application has been rejected. The unit may apply again.' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ status: 'Rejected', round: 2 }));
    await settle();
  });

  it('lets the assessor check the bank account details', async () => {
    await open();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ bank: true }));
    await settle();
    expect(el.textContent).toContain('Bank account details');
    expect(el.textContent).toContain('123456789012, SBIN0001234, SBI, Kanpur');
    expect(el.querySelector('input[type="radio"][name="c-_bank/0/account"][value="No"]')).not.toBeNull();
  });

  it('asks the assessor to accept or return an application first', async () => {
    await open();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail({ status: 'WithAssessor', accepted: false }));
    await settle();
    expect(el.querySelectorAll('input[type="radio"]').length).toBe(0);
    button('Accept').click();
    await settle();
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900/accept').flush({ message: 'Application accepted.' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/assessor/900').flush(detail());
    await settle();
    expect(el.querySelectorAll('input[type="radio"]').length).toBe(4);
  });

  // ----- 2026-12-30 (old-versus-new rule 50): a document is marked only once it was opened; the certificate with source and screenshot -----

  const URL = '/api/staff/scheme-verification/assessor/900';
  const DOC = 'technologies/0/invoice_copy';

  /** The claim with its document under the rule. */
  function ruled(doc: Record<string, unknown> = {}) {
    const d = detail();
    const f = d.sections[0].items[0].fields[1] as unknown as Record<string, unknown>;
    Object.assign(f, { openFirst: true, isCertificate: true }, doc);
    return d;
  }
  const row = () => el.querySelector(`a[href="${URL}/files/a.pdf"]`)!.closest('tr')!;
  const radio = (v: string) => el.querySelector(`input[type="radio"][name="c-${DOC}"][value="${v}"]`) as HTMLInputElement | null;
  async function type(id: string, value: string) {
    const box = el.querySelector(`[id="${id}"]`) as HTMLInputElement;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    await settle();
  }
  async function pick(name: string, size = 10) {
    const box = el.querySelector(`[id="shot-${DOC}"]`) as HTMLInputElement;
    Object.defineProperty(box, 'files', { configurable: true, value: [new File([new Uint8Array(size)], name)] });
    box.dispatchEvent(new Event('change'));
    await settle();
  }
  async function view() {
    const a = row().querySelector('a') as HTMLAnchorElement;
    a.addEventListener('click', (e) => e.preventDefault());
    a.click();
    await settle();
  }

  it('offers Valid / Not valid of a document only once it was opened; an answer needs no opening', async () => {
    await open();
    http.expectOne(URL).flush(ruled());
    await settle();
    expect(radio('Yes')).toBeNull();
    expect(text(row())).toContain('Open the document to mark it.');
    expect(el.querySelector('input[name="c-technologies/0/amount_paid"]')).not.toBeNull();

    await view();
    expect(radio('Yes')).not.toBeNull();
    expect(radio('No')).not.toBeNull();
  });

  it('a document opened before shows when, and a replaced one is opened again with its earlier check shown', async () => {
    await open();
    http.expectOne(URL).flush(ruled({
      files: [{ name: 'b.pdf', url: `${URL}/files/a.pdf`, isPdf: true, openedOn: null }],
      check: { status: 'No', remarks: 'Not legible', round: 0, by: 'DA1', on: '2026-11-19T10:00:00' },
    }));
    await settle();
    expect(radio('No')).toBeNull();
    expect(text(row())).toContain('Not valid');
    expect(text(row())).toContain('Not legible');
    expect(text(row())).toContain('Open the document to mark it again.');

    http.verify();
    TestBed.resetTestingModule();
    await open();
    http.expectOne(URL).flush(ruled({ files: [{ name: 'a.pdf', url: `${URL}/files/a.pdf`, isPdf: true, openedOn: '2026-12-30T10:15:00' }] }));
    await settle();
    expect(radio('Yes')).not.toBeNull();
    expect(text(row())).toContain('Opened on 30 Dec 2026, 10:15');
  });

  it('the certificate marked valid needs the source of validation and a screenshot, which are saved with it', async () => {
    await open();
    http.expectOne(URL).flush(ruled());
    await settle();
    await view();
    radio('Yes')!.click();
    await settle();
    expect(text(row())).toContain('Source of Validation');
    expect(text(row())).toContain('(Valid file types: PDF/JPG/PNG, file size < 2MB)');

    button('Save').click();
    await settle();
    http.expectNone(`${URL}/checks`);
    expect(el.querySelector('.alert-danger')!.textContent).toContain('enter the source of validation and upload a screenshot');
    expect([...row().querySelectorAll('.help-block')].map(text)).toEqual(['This is required.', 'This is required.']);

    await type(`src-${DOC}`, 'https://www.bis.gov.in/check');
    // Too big or another kind of file: refused on the page.
    await pick('big.png', 2 * 1024 * 1024 + 1);
    await pick('list.xlsx');
    http.expectNone(`${URL}/screenshots`);
    expect(text(row())).toContain('Please upload valid document (PDF / JPG / PNG, less than 2 MB).');

    await pick('bis.png');
    const up = http.expectOne(`${URL}/screenshots`);
    expect((up.request.body as FormData).get('path')).toBe(DOC);
    up.flush({ name: 's1.png' });
    await settle();
    expect(text(row())).toContain('bis.png');
    await type(`rem-${DOC}`, 'Matches');
    button('Save').click();
    await settle();
    const save = http.expectOne(`${URL}/checks`);
    expect(save.request.body).toEqual({ checks: [{ path: DOC, status: 'Yes', remarks: 'Matches', source: 'https://www.bis.gov.in/check', screenshots: ['s1.png'] }] });
    save.flush({ message: 'Checks saved.' });
    await settle();
    http.expectOne(URL).flush(ruled());
    await settle();
  });

  it('Not valid asks for the remark only, and another document marked valid for nothing', async () => {
    await open();
    http.expectOne(URL).flush(ruled({ isCertificate: false }));
    await settle();
    await view();
    radio('Yes')!.click();
    await settle();
    expect(el.querySelector(`[id="src-${DOC}"]`)).toBeNull();
    button('Save').click();
    await settle();
    const save = http.expectOne(`${URL}/checks`);
    expect(save.request.body).toEqual({ checks: [{ path: DOC, status: 'Yes', remarks: null }] });
    save.flush({ message: 'Checks saved.' });
    await settle();
    http.expectOne(URL).flush(ruled({ files: [{ name: 'a.pdf', url: `${URL}/files/a.pdf`, isPdf: true, openedOn: '2026-12-30T10:15:00' }] }));
    await settle();
    radio('No')!.click();
    await settle();
    expect(el.querySelector(`[id="src-${DOC}"]`)).toBeNull();
    expect(el.querySelector(`input[data-path="${DOC}"]`)).not.toBeNull();
  });
});
