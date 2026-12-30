import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ASSESSMENT_SYSTEM } from './assessment-shared';
import { DaDetails } from './assessment.api';
import { DaDetailsPage, submitToast } from './da-details';
import { BASIC_INFO, flushBasicInfo } from '../case-overview/basic-compare.testing';
import { BasicInfo, SA_FORM } from '../case-overview/basic-compare';
import { ToastService } from '../toast';
import { NO_REVIEW } from '../monitoring/review.api';

const BASE = '/api/staff/assessment/da/ZEDMSME000001/Bronze';

function details(overrides: Partial<DaDetails> = {}): DaDetails {
  return {
    zedId: 'ZEDMSME000001',
    certification: 'Bronze',
    role: 'DesktopAssessor',
    msme: { ZedId: 'ZEDMSME000001', PUnitName: 'Unit 1', CertificationStatus: 3, NcCount: 0, SecNcCount: 0, AgencyName: 'Agency One', CertificationBodyUserId: 'AGENCY1' },
    products: [{ Id: 21, ProductName: 'Bolt', PhotoUrl: BASE + '/files/mobileapi/Photos/ZEDMSME000001/Bronze/BasicInfo/p.jpg', ProductOpened: true, DescriptionOpened: true, DescriptionKind: null }],
    rawMaterials: [],
    sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', ValidationRequired: 1, IsAssessmentExcempted: null }],
    requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: null, OpenedFlag: true }],
    options: [{ SectionCode: '1', RequirementCode: '2', OptionCode: '1', OptionName: 'Has a quality policy' }],
    subOptions: [],
    evidences: [{ Id: 31, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Policy', ValidationRequired: true, Opened: true, FileUrl: BASE + '/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/5551.pdf', Screenshots: [] }],
    photos: [{ Id: 61, PhotoType: 'SiteExteriorPhotos', DocumentOpenedTime: 0, Url: BASE + '/files/mobileapi/Photos/ZEDMSME000001/Bronze/SiteExteriorPhotos/777.jpg' }],
    location: { Latitude: '28.6', Longitude: '77.2' },
    esgCheckList: [],
    ncRounds: [],
    permissions: { canAssess: true, canFinalSubmit: true, canWithdrawExemption: false, review: NO_REVIEW },
    ...overrides,
  };
}

describe('DaDetailsPage', () => {
  let fixture: ComponentFixture<DaDetailsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function flushConfig() {
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
  }

  function button(label: string): HTMLInputElement | HTMLButtonElement | undefined {
    return Array.from(el.querySelectorAll<HTMLInputElement | HTMLButtonElement>('input[type=button], input[type=submit], button')).find(
      (b) => (b instanceof HTMLInputElement ? b.value : b.textContent?.trim()) === label,
    );
  }

  // 2026-11-18 (the new staff-14 series): a tab is named by its .uv-tab-name (its count pill beside it).
  function tab(label: string) {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-link')).find((b) => (b.querySelector('.uv-tab-name') ?? b).textContent?.trim() === label)!.click();
  }

  async function open(data: DaDetails, info: BasicInfo = BASIC_INFO) {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'bronze');
    await settle();
    flushConfig();
    http.expectOne(BASE).flush(data);
    await settle();
    flushBasicInfo(http, info);
    await settle();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DaDetailsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(DaDetailsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
  });

  afterEach(() => {
    // The "to validate" panel (App Forms, migration 0080) asks for its checks.
    for (const r of http.match((req) => req.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
    for (const r of http.match((req) => req.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    // The Basic information tab's "Additional information" panel (the Admin's fields of other forms).
    for (const r of http.match((req) => /\/api\/staff\/app-form-values\/[^/]+\/[^/]+$/.test(req.url))) r.flush([]);
    flushBasicInfo(http);
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    http.verify();
  });

  it('shows the overview and the parameters with the assessor controls', async () => {
    await open(details());
    const text = el.textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('ZEDMSME000001');
    expect(text).toContain('Agency One');
    expect(text).toContain('AGENCY1');
    // 2026-11-21 (audit item 10): every tab has its name, and and the level shows no "Z" medal.
    expect([...el.querySelectorAll('[role="tab"]')].every((b) => !!b.getAttribute('aria-label'))).toBe(true);
    expect(el.querySelector('#da-tab-3')!.getAttribute('aria-label')).toBe('Parameters');
    // 2026-11-22 (the product owner): no level medal icon at all, only the level name.
    expect(el.querySelector('.lm-dot')).toBeNull();
    // 2026-12-15 (the user, approved design): the submission confirmations only on Parameters (no Closing Meeting tab here).
    expect(el.querySelector('zed-checklist-records')).toBeNull();

    tab('Parameters');
    await settle();
    expect(el.textContent).toContain('Has a quality policy');
    expect(el.querySelector('zed-checklist-records')).not.toBeNull();
    const pdf = el.querySelector<HTMLAnchorElement>('a[href$="Evidences/5551.pdf"]')!;
    expect(pdf.getAttribute('target')).toBe('_blank');
    expect(button('Validate')).toBeTruthy();
    expect(button('Final Submit')).toBeTruthy();
  });

  it('saves the conformance of a requirement and reloads', async () => {
    await open(details());
    tab('Parameters');
    await settle();
    // The requirement's Validate button is in the conformance block of its card.
    el.querySelector<HTMLInputElement>('[data-requirement="11"] .zp-conf input[type=button]')!.click();
    await settle();

    el.querySelector<HTMLInputElement>('input[name=conformance][value=No]')!.click();
    await settle();
    el.querySelector<HTMLInputElement>('input[type=submit]')!.click();
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Please enter remarks.');
    http.expectNone(BASE + '/requirements/11/conformance');

    const remarks = el.querySelector<HTMLTextAreaElement>('#daConfRemarks')!;
    remarks.value = 'Policy missing';
    remarks.dispatchEvent(new Event('input'));
    await settle();
    el.querySelector<HTMLInputElement>('input[type=submit]')!.click();
    await settle();

    const req = http.expectOne(BASE + '/requirements/11/conformance');
    expect(req.request.body).toEqual({ conformance: 'No', remarks: 'Policy missing' });
    req.flush({ message: 'Data Updated' });
    await settle();
    http.expectOne(BASE).flush(details());
    await settle();
    expect(el.querySelector('.modal')).toBeNull();
  });

  // 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform").
  it('answers each checkpoint on its row; Partial / No ask the actions; the conformance follows automatically', async () => {
    const checkpoints = [
      { id: 501, requirementId: 11, optionCode: '1', text: 'Has a quality policy', actions: ['Write the policy', 'Display it'],
        evidences: [{ id: 31, name: 'Policy', mandatory: true, uploaded: true, verified: 'Yes' }],
        desktop: null, site: null, baseline: null, review1: null, review2: null },
      { id: 502, requirementId: 11, optionCode: '2', text: 'Staff know the policy', actions: ['Train the staff'], evidences: [],
        desktop: { value: 'Partial' as const, actions: ['Train the staff'], remarks: null }, site: null, baseline: null, review1: null, review2: null },
    ];
    await open(details({ checkpoints, options: [...details().options, { SectionCode: '1', RequirementCode: '2', OptionCode: '2', OptionName: 'Staff know the policy' }] }));
    tab('Parameters');
    await settle();
    const card = () => el.querySelector('[data-requirement="11"]')!;
    // 2026-12-11 (approved design): checkpoints as cards; no requirement conformance / remarks box (automatic, head chip only).
    expect(card().querySelector('.zp-cps-label')!.textContent!.trim()).toBe('Checkpoints');
    expect(card().querySelector('.zp-conf, [data-remarks]')).toBeNull();
    expect(card().querySelector('[data-req-status]')!.textContent!.trim()).toBe('Pending');
    expect([...card().querySelectorAll('[data-checkpoint] .cpk-num')].map((n) => n.textContent!.trim())).toEqual(['1.2.1', '1.2.2']);
    expect(card().querySelector('[data-side="site"]')).toBeNull();
    const row1 = () => card().querySelector('[data-checkpoint="501"]')!;
    expect(row1().querySelector('[data-not-answered]')).not.toBeNull();
    expect(row1().querySelector('[data-evidence-row="doc"]')!.textContent).toContain('Mandatory');
    expect([...row1().querySelectorAll('.cpk-opt')].map((b) => b.textContent!.trim())).toEqual(['Yes', 'Partial', 'No']);

    // No: the Admin's actions open under the checkpoint; nothing is saved until one is ticked.
    row1().querySelector<HTMLButtonElement>('[data-answer="No"]')!.click();
    await settle();
    expect(row1().querySelector('[data-answer="No"]')!.classList).toContain('on');
    expect(row1().querySelector('[data-actions-box] .cpk-hint')!.textContent!.trim()).toBe('Shown for Partial or No. Tick what the unit must do.');
    http.expectNone((r) => r.url.includes('/checkpoints/501'));
    row1().querySelector<HTMLInputElement>('[data-actions-box] input[type=checkbox]')!.click();
    await settle();
    const req = http.expectOne(BASE + '/requirements/11/checkpoints/501');
    expect(req.request.body).toEqual({ answer: 'No', actions: ['Write the policy'], remarks: null });
    req.flush({ message: 'Data Updated', conformance: 'No' });
    await settle();
    http.expectOne(BASE).flush(details({
      options: [...details().options, { SectionCode: '1', RequirementCode: '2', OptionCode: '2', OptionName: 'Staff know the policy' }],
      requirements: [{ ...details().requirements[0], Conformance: 'No' }],
      checkpoints: [{ ...checkpoints[0], desktop: { value: 'No', actions: ['Write the policy'], remarks: null } }, checkpoints[1]],
    }));
    await settle();
    expect(card().querySelector('[data-req-status]')!.textContent!.trim()).toBe('Does not conform');
    // 2026-12-11 (the user: "Drop the remarks check"): no requirement remarks asked for a requirement with checkpoints.
    expect(card().querySelector('[data-remarks-required]')).toBeNull();

    // Yes is saved at once.
    card().querySelector<HTMLButtonElement>('[data-checkpoint="502"] [data-answer="Yes"]')!.click();
    await settle();
    const yes = http.expectOne(BASE + '/requirements/11/checkpoints/502');
    expect(yes.request.body).toEqual({ answer: 'Yes', actions: [], remarks: null });
    yes.flush({ message: 'Data Updated', conformance: 'No' });
    await settle();
    http.expectOne(BASE).flush(details());
    await settle();
  });

  it('refuses an answer the server refuses with a toast, and conforms when every checkpoint is Yes', async () => {
    const checkpoints = [
      { id: 501, requirementId: 11, optionCode: '1', text: 'Has a quality policy', actions: [], evidences: [],
        desktop: { value: 'Yes' as const, actions: [], remarks: null }, site: null, baseline: null, review1: null, review2: null },
      { id: 502, requirementId: 11, optionCode: '2', text: 'Staff know it', actions: [], evidences: [],
        desktop: { value: 'Yes' as const, actions: [], remarks: null }, site: null, baseline: null, review1: null, review2: null },
    ];
    await open(details({ checkpoints, options: [...details().options, { SectionCode: '1', RequirementCode: '2', OptionCode: '2', OptionName: 'Staff know the policy' }], requirements: [{ ...details().requirements[0], Conformance: 'Yes', AssessorRemarks: 'Policy displayed\nStaff aware' }] }));
    tab('Parameters');
    await settle();
    const card = el.querySelector('[data-requirement="11"]')!;
    expect(card.querySelector('[data-req-status]')!.textContent!.trim()).toBe('Conforms');
    expect(card.querySelector('[data-remarks]')).toBeNull();
    // No without Admin actions asks what is needed (a remark), then saves it.
    card.querySelector<HTMLButtonElement>('[data-checkpoint="502"] [data-answer="No"]')!.click();
    await settle();
    const box = card.querySelector('[data-checkpoint="502"] [data-remark-box] textarea') as HTMLTextAreaElement;
    box.value = 'Train the staff';
    box.dispatchEvent(new Event('input'));
    await settle();
    card.querySelector<HTMLButtonElement>('[data-checkpoint="502"] [data-save-remark]')!.click();
    await settle();
    const req = http.expectOne(BASE + '/requirements/11/checkpoints/502');
    expect(req.request.body).toEqual({ answer: 'No', actions: [], remarks: 'Train the staff' });
    req.flush({ title: 'Checkpoint 2: Yes needs every mandatory evidence.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(TestBed.inject(ToastService).toasts().at(-1)!.title).toContain('Checkpoint 2');
  });

  // 2026-12-02 (the user: "conformance section is already there. This is not needed."): documents as PDF chips, no table.
  it('lists a checkpoint\'s documents under it as PDF chips, with no Verified / Source / Screenshots columns or document Validate', async () => {
    const checkpoints = [
      { id: 501, requirementId: 11, optionCode: '1', text: 'Has a quality policy', actions: [],
        evidences: [{ id: 31, name: 'Policy', mandatory: true, uploaded: true, verified: null }],
        desktop: { value: 'Yes' as const, actions: [], remarks: null }, site: null, baseline: null, review1: null, review2: null },
    ];
    await open(details({ checkpoints }));
    tab('Parameters');
    await settle();
    const cp = el.querySelector('[data-requirement="11"] [data-checkpoint="501"]')!;
    // 2026-12-11 (approved design): one row per document with its name and a View button.
    expect(cp.querySelector('[data-evidence-row="doc"] a.cpk-view[href$="Evidences/5551.pdf"]')).not.toBeNull();
    expect(cp.querySelector('[data-evidence-row="doc"] .cpk-evn')!.textContent).toContain('Policy');
    expect(cp.querySelector('[data-answer="Yes"]')!.classList).toContain('on');
    expect(el.querySelector('.zp-ev-table, .zp-ev-verified, .zp-ev-source, .zp-ev-shots, .zp-ev-act')).toBeNull();
    expect(button('Validate')).toBeUndefined();
    // No evidence is left for the whole requirement.
    expect(el.querySelector('[data-requirement="11"] .zp-req-body > .zp-doc-list')).toBeNull();
  });

  it('shows no assessor controls to other roles', async () => {
    await open(details({
      role: 'QC',
      msme: { ZedId: 'ZEDMSME000001', CertificationStatus: 3, NcCount: 0 },
      permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review: NO_REVIEW },
    }));
    expect(el.textContent).not.toContain('Agency Name');
    tab('Parameters');
    await settle();
    expect(button('Validate')).toBeUndefined();
    expect(button('Final Submit')).toBeUndefined();
    expect(el.querySelector('input[type=radio]')).toBeNull();
    // 2026-11-21 (UI audit C1): Home › Assessment details › the unit (no "Desktop verification" for other logins).
    expect([...el.querySelectorAll('.zc-crumb a, .zc-crumb span:not(.zc-sep):not(.zc-lvl)')].map((c) => c.textContent!.trim())).toEqual(['Home', 'Assessment details', 'ZEDMSME000001']);
  });

  // 2026-12-07 (ZEDM000037 Bronze 2.1: "I have done the entire assessment but not able to submit").
  describe('a requirement whose documents the unit did not upload', () => {
    const cp = (id: number, desktop: { value: 'Yes' | 'Partial' | 'No'; actions: string[]; remarks: null } | null = null, actions = ['SOP 2', 'SOP 3']) => ({
      id, requirementId: 11, optionCode: String(id - 500), text: 'SOPs for processes', actions, evidences: [], desktop, site: null, baseline: null, review1: null, review2: null,
    });
    const notUploaded = { Id: 31, SectionCode: '1', RequirementCode: '2', EvidenceName: 'SOP', ValidationRequired: false, Opened: false, SyncedDate: null, NcCount: 0, FileUrl: '', Screenshots: [] };

    it('can be answered: documents not uploaded are not listed and do not lock it', async () => {
      await open(details({ requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: null, OpenedFlag: null }], evidences: [notUploaded], checkpoints: [cp(501)] }));
      tab('Parameters');
      await settle();
      const card = el.querySelector('[data-requirement="11"]')!;
      expect([...card.querySelectorAll('[data-checkpoint="501"] .cpk-opt')].map((b) => b.textContent!.trim())).toEqual(['Yes', 'Partial', 'No']);
      // 2026-12-14 (the user: "Please only show the submitted evidence"): a document not sent is not listed.
      expect(card.querySelector('[data-checkpoint="501"] [data-evidence-row="doc"]')).toBeNull();
      expect(card.querySelector('[data-open-first]')).toBeNull();
    });

    // 2026-12-30 (rule 63): "if assessor has not uploaded this, please do not show".
    const optional = { ...notUploaded, Id: 33, EvidenceName: 'Optional paper', OptionalMissing: true };
    const withOptional = () => details({ requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: 'Yes', OpenedFlag: null }], evidences: [notUploaded, optional], checkpoints: [] });

    it('lists an optional document not sent while the assessor answers', async () => {
      await open(withOptional());
      tab('Parameters');
      await settle();
      expect(el.querySelector('[data-evidence="33"]')).not.toBeNull();
    });

    it('does not list it once the assessment is only read', async () => {
      const read = withOptional();
      await open({ ...read, permissions: { ...read.permissions, canAssess: false, canFinalSubmit: false } });
      tab('Parameters');
      await settle();
      expect(el.querySelector('[data-evidence="31"]')).not.toBeNull();
      expect(el.querySelector('[data-evidence="33"]')).toBeNull();
    });

    it('stays locked, with the reason, while an uploaded document is not opened', async () => {
      const uploaded = { ...notUploaded, Id: 32, SyncedDate: 'Dec 1', FileUrl: BASE + '/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/1.pdf' };
      await open(details({ requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: null, OpenedFlag: null }], evidences: [notUploaded, uploaded], checkpoints: [cp(501)] }));
      tab('Parameters');
      await settle();
      const card = el.querySelector('[data-requirement="11"]')!;
      expect(card.querySelector('[data-checkpoint="501"] .cpk-opt')).toBeNull();
      expect(card.querySelector('[data-open-first]')!.textContent!.trim()).toBe('Open every document before answering.');
    });

    // 2026-12-30 (rule 56): each checkpoint waits for its own documents only.
    it('holds only the checkpoint whose document is not opened', async () => {
      const file = (Id: number, OptionCode: string, EvidenceName: string, Opened: boolean) => ({ ...notUploaded, Id, OptionCode, EvidenceName, Opened, SyncedDate: 'Dec 1', FileUrl: BASE + '/files/mobileapi/Photos/ZEDMSME000001/Bronze/Evidences/' + Id + '.pdf' });
      const own = (id: number, evidence: number, name: string) => ({ ...cp(id), evidences: [{ id: evidence, name, mandatory: true, uploaded: true, verified: null }] });
      await open(details({
        requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: null, OpenedFlag: null }],
        evidences: [file(41, '1', 'Chart', true), file(42, '2', 'Record', false)], checkpoints: [own(501, 41, 'Chart'), own(502, 42, 'Record'), cp(503)],
      }));
      tab('Parameters');
      await settle();
      const answers = (id: number) => [...el.querySelectorAll('[data-checkpoint="' + id + '"] .cpk-opt')].map((b) => b.textContent!.trim());
      expect(answers(501)).toEqual(['Yes', 'Partial', 'No']);
      expect(answers(502)).toEqual([]);
      expect(answers(503)).toEqual(['Yes', 'Partial', 'No']);
      expect(el.querySelectorAll('[data-open-first]').length).toBe(1);
    });

    it('shows actions ticked before the Admin changed the list, and sends only the current ones', async () => {
      await open(details({ checkpoints: [cp(501, { value: 'Partial', actions: ['Old action'], remarks: null }, ['raw material area', 'production area'])] }));
      tab('Parameters');
      await settle();
      const row = () => el.querySelector('[data-checkpoint="501"]')!;
      expect(row().querySelector('[data-retired-action] label')!.textContent!.trim()).toBe('Old action');
      expect(row().querySelector('[data-retired-action] small')!.textContent!.trim()).toBe('Ticked earlier; no longer in the actions list');
      expect(row().querySelector('.cpk-err')).not.toBeNull();
      row().querySelector<HTMLInputElement>('[data-actions-box] input[type=checkbox]:not([disabled])')!.click();
      await settle();
      const req = http.expectOne(BASE + '/requirements/11/checkpoints/501');
      expect(req.request.body).toEqual({ answer: 'Partial', actions: ['raw material area'], remarks: null });
      req.flush({ message: 'Data Updated', conformance: 'No' });
      await settle();
      http.expectOne(BASE).flush(details());
      await settle();
    });
  });

  it('runs the final-submit check before the pop-up and shows its message', async () => {
    await open(details());
    tab('Parameters');
    await settle();
    button('Final Submit')!.click();
    await settle();
    http.expectOne(BASE + '/final-submit/check').flush({ allowed: false, message: 'You may have missed assessment of one or more products. Please review.', raisesNc: false });
    await settle();
    expect(el.querySelector('[data-submit-gate]')!.textContent).toContain('missed assessment of one or more products');
    expect(el.querySelector('.modal')).toBeNull();
    // 2026-12-02 (the user: "not getting any message"): a toast, and right above the button what is incomplete, as links.
    const toasts = TestBed.inject(ToastService).toasts();
    expect(toasts.at(-1)).toMatchObject({ tone: 'error', title: 'Final submit not possible', message: 'You may have missed assessment of one or more products. Please review.' });
    const gate = el.querySelector('[data-submit-gate]')!;
    expect(gate.closest('zed-submit-gate')!.nextElementSibling!.classList).toContain('submit-bar');
    expect(gate.querySelector('[data-gate="parameters"]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('1 parameter is not complete: Leadership (1.2)');
    expect(el.querySelector('[data-left]')!.textContent!.trim()).toBe('1 of 1 parameters left');
    gate.querySelector<HTMLButtonElement>('[data-gate="basic"] .zc-gate-link')!.click();
    await settle();
    expect(el.querySelector('zed-basic-compare')).not.toBeNull();
    tab('Parameters');
    await settle();

    button('Final Submit')!.click();
    await settle();
    http.expectOne(BASE + '/final-submit/check').flush({
      allowed: true, message: null, raisesNc: false, checklist: [{ id: 'coi', text: 'I have no conflict of interest with the unit.' }],
    });
    await settle();
    const submit = Array.from(el.querySelectorAll<HTMLInputElement>('.modal input[type=button]')).find((b) => b.value === 'Submit')!;
    expect(submit.disabled).toBe(true);

    // 2026-11-17 (approved): the fairness box and every item of the Admin's checklist, then the ticks go with the submit.
    el.querySelector<HTMLInputElement>('.modal .checkbox-inline input[type=checkbox]')!.click();
    await settle();
    expect(submit.disabled).toBe(true);
    el.querySelector<HTMLInputElement>('[data-check="coi"]')!.click();
    await settle();
    // 2026-12-14: and the "eligible for higher level certification" Yes / No.
    expect(submit.disabled).toBe(true);
    el.querySelector<HTMLInputElement>('[data-eligible-no]')!.click();
    await settle();
    // 2026-12-15 (approved design): and the final remarks; the footer lists what is still needed.
    expect(submit.disabled).toBe(true);
    expect(el.querySelector('[data-needs]')!.textContent).toContain('final remarks');
    const remarks = el.querySelector<HTMLTextAreaElement>('#daFsRemarks')!;
    remarks.value = 'All checked';
    remarks.dispatchEvent(new Event('input'));
    await settle();
    expect(submit.disabled).toBe(false);
    expect(el.querySelector('[data-needs]')!.textContent).toContain('Ready to submit');
    submit.click();
    await settle();
    const req = http.expectOne(BASE + '/final-submit');
    expect(req.request.body).toEqual({ remarks: 'All checked', checklist: ['coi'], eligibleForHigherLevel: 'No' });
    req.flush({ message: 'Assessment submitted.' });
    await settle();
    http.expectOne(BASE).flush(details({ msme: { ZedId: 'ZEDMSME000001', CertificationStatus: 5, NcCount: 0, SecNcCount: 0 } }));
    await settle();
    // 2026-12-17 (certification e2e): the notice says what happened, not "Data Updated".
    expect(el.textContent).toContain('Desktop verification submitted to the agency');
  });

  it('lets the allotted agency edit remarks and final submit after both confirmations', async () => {
    const review = { editRemarks: true, finalSubmit: true, sendBack: true, reject: false, any: true };
    const agencyView = () => details({
      role: 'Agency',
      msme: { ZedId: 'ZEDMSME000001', CertificationStatus: 5, NcCount: 0, SecNcCount: 0 },
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: 'Yes', AssessorRemarks: 'Seen' }],
      permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review },
    });
    await open(agencyView());
    expect(el.querySelector('.alert-info')).toBeNull();
    tab('Parameters');
    await settle();
    expect(button('Validate')).toBeUndefined();
    expect(button('Reject')).toBeUndefined();

    button('Edit Remarks')!.click();
    await settle();
    const text = el.querySelector<HTMLTextAreaElement>('#reviewRemarksText')!;
    expect(text.value).toBe('Seen');
    text.value = 'Checked by agency';
    text.dispatchEvent(new Event('input'));
    await settle();
    button('Update')!.click();
    await settle();
    const remarks = http.expectOne('/api/staff/monitoring/review/ZEDMSME000001/Bronze/remarks');
    expect(remarks.request.body).toEqual({ kind: 'requirement', id: 11, remarks: 'Checked by agency' });
    remarks.flush({ message: 'Remarks updated.' });
    await settle();
    http.expectOne(BASE).flush(agencyView());
    await settle();

    button('Final Submit')!.click();
    await settle();
    const submit = () => Array.from(el.querySelectorAll<HTMLInputElement>('.modal input[type=button]')).find((b) => b.value === 'Submit')!;
    expect(submit().disabled).toBe(true);
    // 2026-11-17 (approved): the Admin's agency quality-check checklist of the desktop stage.
    http.expectOne('/api/staff/submission-checklists/items/agency-qc?stage=Desktop').flush({
      title: 'Agency quality check',
      items: [{ id: 'exemptions', text: 'I have reviewed all the exemptions.' }, { id: 'quality', text: 'The quality check is done.' }],
    });
    await settle();
    expect(el.querySelector('[data-checklist-count]')!.textContent).toContain('0 of 2 ticked');
    el.querySelector<HTMLInputElement>('[data-check="exemptions"]')!.click();
    await settle();
    expect(submit().disabled).toBe(true);
    el.querySelector<HTMLInputElement>('[data-check="quality"]')!.click();
    await settle();
    expect(submit().disabled).toBe(false);
    submit().click();
    await settle();
    const req = http.expectOne('/api/staff/monitoring/review/ZEDMSME000001/Bronze/final-submit');
    expect(req.request.body).toEqual({ checklist: ['exemptions', 'quality'] });
    req.flush({ message: 'Certification completed. The certificate has been mailed to the MSME.' });
    await settle();
    http.expectOne(BASE).flush(details({ role: 'Agency', permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review: NO_REVIEW } }));
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('certificate has been mailed');
    expect(button('Final Submit')).toBeUndefined();
  });

  it('asks for send back remarks and shows server errors', async () => {
    const review = { editRemarks: false, finalSubmit: false, sendBack: true, reject: true, any: true };
    await open(details({ role: 'MasterAdmin', msme: { ZedId: 'ZEDMSME000001', CertificationStatus: 7, NcCount: 6, SecNcCount: 0 },
      permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review } }));
    tab('Parameters');
    await settle();
    button('Send Back to Assessor')!.click();
    await settle();
    const submit = () => Array.from(el.querySelectorAll<HTMLInputElement>('.modal input[type=button]')).find((b) => b.value === 'Submit')!;
    expect(submit().disabled).toBe(true);
    const text = el.querySelector<HTMLTextAreaElement>('#reviewSendBack')!;
    text.value = 'Please recheck';
    text.dispatchEvent(new Event('input'));
    await settle();
    submit().click();
    await settle();
    const req = http.expectOne('/api/staff/monitoring/review/ZEDMSME000001/Bronze/send-back');
    expect(req.request.body).toEqual({ remarks: 'Please recheck' });
    req.flush({ title: 'This action is not available for the assessment in its current status.' }, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('not available');
  });

  it('shows the overview as the record tables, the location map and the timeline (2026-12-06, approved design)', async () => {
    // 2026-11-21 (UI audit W8): the empty parts of the stored address ("Block:- ,") are left out.
    await open(details({ msme: { ...details().msme, PlantAddress: 'Plot 4, Block:- , Industrial Area, Road: ', Certification: 'Bronze' } }));
    const cards = [...el.querySelectorAll('zed-case-summary .zc-ov-main > .zc-card')];
    expect(cards.map((c) => c.querySelector('.zc-card-title')!.textContent!.trim())).toEqual(['Unit', 'Assessment', 'Location']);
    const cell = (key: string) => el.querySelector(`[data-cell="${key}"]`)!;
    const value = (key: string) => cell(key).textContent!.replace(/\s+/g, ' ').trim();
    const labels = (card: Element) => [...card.querySelectorAll('th[scope="row"]')].map((d) => d.textContent!.trim());
    // The rows without a value (Udyam number, desktop assessor) are left out.
    expect(labels(cards[0])).toEqual(['Unit name', 'Level', 'Same PAN units', 'Unit address']);
    expect(labels(cards[1])).toEqual(['Assessment agency', 'Mode', 'Result', 'Completed']);
    expect(value('unit-name')).toBe('Unit 1');
    expect(cell('level').querySelector('.zc-strong')!.textContent!.trim()).toBe('Bronze');
    // The ID before the name.
    expect(cell('agency').querySelector('zed-person-link')!.textContent!.trim()).toBe('Agency One');
    expect(cell('agency').querySelector('.zc-id')!.textContent!.trim()).toBe('AGENCY1');
    expect(value('completed')).toBe('Not yet');
    expect(cell('result').querySelector('.zc-res')).not.toBeNull();
    // The address takes its own row; its coordinates and map are on the location card.
    expect(cell('address').getAttribute('colspan')).toBe('3');
    expect(value('address')).toContain('Plot 4, Industrial Area');
    expect(cards[2].querySelector('.zc-geo strong')!.textContent!.trim()).toBe('28.6, 77.2');
    expect(cards[2].querySelector('iframe.zc-map-frame')).not.toBeNull();
    const map = cards[2].querySelector<HTMLAnchorElement>('a.zc-map-open')!;
    expect(map.getAttribute('href')).toBe('https://www.google.com/maps?q=28.6,77.2');
    expect(map.getAttribute('target')).toBe('_blank');
    // The stages as the timeline beside them.
    expect([...el.querySelectorAll('zed-case-summary .zc-tl .zc-tl-t')].map((x) => x.textContent!.trim())).toEqual(
      ['Documents submitted', 'Allotted', 'NCs closed', 'Verified', 'Certified']);
    // The four cards that opened the other tabs are gone (their counts stay on the tabs); no old summary card.
    expect(el.querySelector('.ov-links, .ov-link, .summary, .zc-grid')).toBeNull();
    expect([...el.querySelectorAll('.nav-link .uv-tab-n')].length).toBeGreaterThan(0);
  });

  it('opens with the header card: the result beside the title, the facts strip, the stages on the timeline and the NC rounds (2026-12-06)', async () => {
    await open(details({ msme: { ...details().msme, BasicInfoStatus: '13 Nov 2026', DocVerifiAllot: '13 Nov 2026', CompletedOn: '14 Nov 2026',
      CertificationStatus: 6, NcCount: 2, SecNcCount: 2, Nc1Raised: '14 Nov 2026', Nc1Submitted: '14 Nov 2026', Nc2Raised: '14 Nov 2026', Nc2Submitted: '14 Nov 2026',
      IsCertified: true } }));
    expect([...el.querySelectorAll('zed-case-header [data-chip]')].map((c) => c.textContent!.trim())).toEqual(['Desktop', 'Certified']);
    expect(el.querySelector('zed-case-header [data-chip="result"]')!.classList).toContain('good');
    // 2026-12-11 (the user): no facts strip and no status line in the header; the Assessment card has them.
    expect(el.querySelector('zed-case-header .zc-facts')).toBeNull();
    expect(el.querySelector('zed-case-header .zc-status')).toBeNull();
    const steps = Array.from(el.querySelectorAll('zed-case-summary .zc-tl li'));
    expect(steps.map((s) => s.querySelector('.zc-tl-t')!.textContent!.trim())).toEqual(['Documents submitted', 'Allotted', 'NCs closed', 'Verified', 'Certified']);
    expect(steps.every((s) => s.classList.contains('zc-tl-done'))).toBe(true);
    expect(steps[2].querySelector('.zc-tl-w')!.textContent!.trim()).toBe('2 of 2');
    const ncs = Array.from(el.querySelectorAll('[data-nc-card] li')).map((li) => li.textContent!.replace(/\s+/g, ' ').trim());
    expect(ncs).toEqual(['NC 1 Raised 14 Nov 2026 · Unit replied 14 Nov 2026 Closed', 'NC 2 Raised 14 Nov 2026 · Unit replied 14 Nov 2026 Closed']);
    expect(Array.from(el.querySelectorAll('.nav-link .uv-tab-name')).map((b) => b.textContent!.trim())).toEqual(
      ['Assessment overview', 'Basic information', 'ESG compliance', 'Parameters']);
  });

  it('does not say Certified without the server saying so, and shows an open NC round', async () => {
    await open(details({ msme: { ...details().msme, BasicInfoStatus: '13 Nov 2026', DocVerifiAllot: '13 Nov 2026', CertificationStatus: 4, NcCount: 1,
      SecNcCount: 1, Nc1Raised: '14 Nov 2026' } }));
    expect(el.querySelector('zed-case-header [data-chip="result"]')!.textContent!.trim()).toBe('NC 1 open');
    const steps = Array.from(el.querySelectorAll('zed-case-summary .zc-tl li'));
    expect(steps.map((s) => s.classList.contains('zc-tl-done'))).toEqual([true, true, false, false, false]);
    expect(steps[2].classList).toContain('zc-tl-now');
    expect(steps[2].getAttribute('aria-current')).toBe('step');
    expect(steps[3].classList).toContain('zc-tl-next');
    expect(steps[2].querySelector('.zc-tl-w')!.textContent!.trim()).toBe('0 of 1');
    expect(el.querySelector('[data-nc-card] li')!.textContent!.replace(/\s+/g, ' ').trim()).toBe("NC 1 Raised 14 Nov 2026 · Awaiting the unit's reply Open");
  });

  it('builds the Basic information tab from App Forms: numbered questions with the apps\' labels, no headings of its own, no selfie (2026-12-02)', async () => {
    await open(details({
      msme: { ...details().msme, BasicInfoStatus: '13 Nov 2026', AuditsConducted: 'Yes', DomesticCustomers: 'Tata' },
      products: [{ ...details().products[0], DescriptionKind: 'pdf', DescriptionUrl: BASE + '/files/desc.pdf', DescriptionOpened: false }],
      photos: [...details().photos, { Id: 62, PhotoType: 'Selfie', Url: BASE + '/files/selfie.jpg' }],
    }));
    tab('Basic information');
    await settle();
    for (const r of http.match((req) => req.url.endsWith('/api/staff/app-form-values/ZEDMSME000001/Bronze'))) r.flush([]);
    await settle();
    const card = el.querySelector('zed-basic-compare')!;
    expect(card.querySelector('.zb-title')).toBeNull(); // 2026-12-03: the tab's heading names it
    expect(card.querySelector('.zb-card')!.getAttribute('aria-label')).toBe('Basic Information');
    // 2026-12-15 (the user, approved design): the questions in sections, in the design's order, numbered "section.n"; a capacity
    // value and its unit as one line.
    expect([...card.querySelectorAll('[data-nav]')].map((b) => b.getAttribute('data-nav'))).toEqual(['photos', 'products', 'business', 'raw', 'capacity', 'other']);
    expect([...card.querySelectorAll('.zb-group .st-title')].map((h) => h.textContent!.trim())).toEqual(
      ['Photos', 'Products', 'Business', 'Raw materials', 'Capacity', 'Outsourcing & energy']);
    const rows = [...card.querySelectorAll('.zb-row')];
    expect(rows.map((r) => r.querySelector('.zb-qno')!.textContent!.trim())).toEqual(['1.1', '2.1', '3.1', '3.2', '4.1', '5.1', '5.2', '6.1', '6.2']);
    // The ZED MSME app's labels; Key International Customers and Raw Materials are not asked (nothing exported or imported).
    expect(rows.map((r) => r.querySelector('.zb-qlabel')!.textContent!.trim())).toEqual([
      'Site Exterior Photos (max. 2 photos)', 'Products', 'Whether 3rd Party Financial Audits are conducted?', 'Key Domestic Customers',
      'Whether Raw Material is imported?', 'Monthly manufacturing capacity', 'Monthly utilization',
      'Processes Outsourced, if any', 'Energy Source(s) used']);
    // One section at a time, Previous / Next naming the next section.
    expect(card.querySelector('[data-group="photos"]')!.hasAttribute('hidden')).toBe(false);
    expect(card.querySelector('[data-group="business"]')!.hasAttribute('hidden')).toBe(true);
    expect(card.querySelector('[data-group="photos"] [data-move="next"]')!.textContent!.trim()).toBe('Next: Products ›');
    expect(el.querySelector('[data-q="auditsConducted"] .zb-da [data-yes-no]')!.textContent!.trim()).toBe('Yes');
    // Bronze desktop only: one side, so no "Desktop (DA)" label on each answer.
    expect(card.querySelector('.zb-side')).toBeNull();
    // Bronze desktop only: no site column; the old headings and the selfie are gone; the same-PAN strip moved to the overview.
    expect(card.querySelector('.zb-sa')).toBeNull();
    expect(card.textContent).not.toContain('Site (SA)');
    // 2026-12-15 (approved design): the site exterior photo not validated yet: "To check" on the section and "2 to check" above
    // (the photo and the product); the head stays teal.
    expect(card.querySelector('[data-nav="photos"] .zb-chip')!.getAttribute('data-mark')).toBe('todo');
    expect(card.querySelector('[data-nav="photos"] .zb-chip')!.textContent!.trim()).toBe('To check');
    expect(card.querySelector('[data-to-validate]')!.textContent!.trim()).toBe('2 to check');
    expect(el.textContent).not.toContain('MSME representative selfie');
    expect(el.textContent).not.toContain('Business details');
    expect(el.querySelector('.tab-pane zed-same-pan, .tab-pane img[src$="selfie.jpg"]')).toBeNull();
    expect(el.querySelector('[data-filter="differs"]')).toBeNull();
    expect(el.querySelector('[data-basic-when]')!.textContent!.trim()).toBe('Answers from the ZED MSME app · submitted 13 Nov 2026');
    // Each product as a small card: name, exported, the two photos; the description PDF is a tile; the decision box under it.
    const product = el.querySelector('[data-q="productDetailsList"] [data-product]')!;
    expect(product.querySelector('.zb-prod-h')!.textContent!.replace(/\s+/g, ' ').trim()).toContain('Bolt');
    const chip = el.querySelector<HTMLAnchorElement>('a[href$="/files/desc.pdf"]')!;
    expect(chip.querySelector('.pdf-tag')!.textContent).toBe('PDF');
    expect(chip.classList).not.toContain('opened');
    expect(el.querySelector('img[src*="pdf-icon"]')).toBeNull();
    expect(product.querySelector('[data-decide]')!.getAttribute('data-v')).toBe('todo');
    // The photo not decided yet: To check with Accept / Not accept.
    const decide = el.querySelector('[data-q="siteExteriorPhotos"] [data-decide]')!;
    expect(decide.querySelector('.zb-dchip')!.textContent!.trim()).toBe('To check');
    expect(decide.querySelector('[data-accept]')).not.toBeNull();
    expect(decide.querySelector('[data-reject]')).not.toBeNull();
  });

  it('puts the site answers beside the desktop ones, without a Differs badge (2026-12-02, 2026-12-03)', async () => {
    await open(details({
      msme: { ...details().msme, AssessmentFlow: 'DesktopOnsite', BasicInfoStatus: '13 Nov 2026', AssessmentDate: '18 Dec 2026',
        DomesticCustomers: 'Tata, Mahindra', SaDomesticCustomers: 'mahindra ,  tata', EnergySources: 'Solar, Electricity', SaEnergySources: 'Electricity',
        RawMaterialImported: 'Yes', SaRawMaterialImported: 'Yes' },
      rawMaterials: [{ ModeOfAssessment: 'DA', RawMaterialName: 'Steel', Percentage: '20', CountryName: 'China' }, { ModeOfAssessment: 'SA', RawMaterialName: 'steel', Percentage: '20', CountryName: 'China' }],
    }));
    tab('Basic information');
    await settle();
    const heads = [...el.querySelectorAll('zed-basic-compare .zb-side')].slice(0, 2).map((h) => h.textContent!.trim());
    expect(heads).toEqual(['Desktop (DA) · ZED MSME app', 'Site (SA) · ZED SA app']);
    expect(el.querySelector('[data-q="domesticCustomers"] .zb-sa')!.textContent).toContain('mahindra');
    // 2026-12-03 (the user): no "Differs" badge and no Differences filter.
    expect(el.querySelector('[data-differs]')).toBeNull();
    expect(el.textContent).not.toContain('Differs');
    expect(el.querySelector('[data-q="energySources"] .zb-sa')!.textContent).toContain('Electricity');
    expect([...el.querySelectorAll('[data-q="rawMaterialsList"] .zb-sa th')].map((h) => h.textContent!.trim())).toEqual(['#', 'Name of Raw Material', '% of raw material imported', 'Name of Country']);
    expect(el.querySelector('[data-basic-when]')!.textContent!.trim()).toBe('Answers from the ZED MSME app · submitted 13 Nov 2026 · Site 18 Dec 2026');
    expect(el.querySelector('[data-filter="differs"]')).toBeNull();
    // 2026-12-14 (the user): no All / Needs attention / Accepted chips and no item count on the tab.
    expect(el.querySelector('.zb-bar .bi-chips')).toBeNull();
    expect(el.textContent).not.toContain('Needs attention');
    expect([...el.querySelectorAll('.nav-link .uv-tab-n')].map((n) => n.textContent!.trim()).some((x) => x.endsWith('items'))).toBe(false);
  });

  it('leaves out the site assessor\'s own questions when the flow has no site step (2026-12-21, the user)', async () => {
    // The Admin's photo questions on the site assessment app's form only (App Forms): never asked in a Desktop flow.
    const photo = (key: string, label: string) => ({ key, label, type: 'photo', custom: true, when: null, columns: null });
    const info: BasicInfo = { ...BASIC_INFO, forms: BASIC_INFO.forms.map((f) => f.form === SA_FORM
      ? { ...f, fields: [photo('saSelfie', 'Assessor Selfie'), photo('saBoard', 'Unit Name Board'), ...f.fields] } : f) };
    await open(details({ msme: { ...details().msme, AssessmentFlow: 'Desktop' } }), info);
    tab('Basic information');
    await settle();
    expect(el.querySelector('zed-basic-compare')).not.toBeNull();
    expect(el.textContent).not.toContain('Assessor Selfie');
    expect(el.textContent).not.toContain('Unit Name Board');
    expect(el.textContent).not.toContain('Not asked');
    expect(el.querySelector('[data-q="siteExteriorPhotos"]')).not.toBeNull();
  });

  it('keeps the site assessor\'s own questions when the flow has a site step (2026-12-21)', async () => {
    const photo = (key: string, label: string) => ({ key, label, type: 'photo', custom: true, when: null, columns: null });
    const info: BasicInfo = { ...BASIC_INFO, forms: BASIC_INFO.forms.map((f) => f.form === SA_FORM ? { ...f, fields: [photo('saBoard', 'Unit Name Board'), ...f.fields] } : f) };
    await open(details({ msme: { ...details().msme, AssessmentFlow: 'DesktopOnsite' } }), info);
    tab('Basic information');
    await settle();
    expect(el.textContent).toContain('Unit Name Board');
  });

  it('says "Not captured yet" on the site side before the site visit (2026-12-02)', async () => {
    await open(details({ msme: { ...details().msme, AssessmentFlow: 'DesktopRemote', DomesticCustomers: 'Tata' } }));
    tab('Basic information');
    await settle();
    expect(el.querySelector('[data-q="domesticCustomers"] .zb-sa [data-pending]')!.textContent!.trim()).toBe('Not captured yet');
    expect(el.querySelector('[data-q="productDetailsList"] .zb-sa')!.textContent).toContain('Not captured yet');
  });

  it('shows no "Before you accept" panel and no tab-bar line on the assessor\'s own screen (2026-12-14, the user)', async () => {
    await open(details());
    for (const r of http.match((req) => req.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    await settle();
    expect(el.querySelector('[data-before-accept]')).toBeNull();
    expect(el.querySelector('.uv-meta')).toBeNull();
    expect(el.querySelector('zed-case-summary')).not.toBeNull();
  });

  it('calls a decided photo remark "Assessor\'s remark" for anyone but the assessor (2026-12-16, Master Admin audit)', async () => {
    const decided = (role: string) => details({ role, permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review: NO_REVIEW },
      photos: [{ ...details().photos[0], IsVerified: 'Yes', AssessorRemarks: 'Board seen' }] });
    await open(decided('MasterAdmin'));
    tab('Basic information');
    await settle();
    const remark = () => el.querySelector('[data-q="siteExteriorPhotos"] [data-decide] p')!.textContent!.replace(/\s+/g, ' ').trim();
    expect(remark()).toBe("Assessor's remark: Board seen");
  });

  it('keeps "Your remark" on a decided photo for the desktop assessor (2026-12-16)', async () => {
    await open(details({ photos: [{ ...details().photos[0], IsVerified: 'Yes', AssessorRemarks: 'Board seen' }] }));
    tab('Basic information');
    await settle();
    expect(el.querySelector('[data-q="siteExteriorPhotos"] [data-decide] p')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Your remark: Board seen');
  });

  it('heads the same checks "Checks on this unit" for the Master Admin and its operation admins, who never accept (2026-12-05)', async () => {
    await open(details({ role: 'MasterAdmin', permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review: NO_REVIEW } }));
    http.expectOne((r) => r.url.endsWith('/same-pan')).flush({ pan: 'ABCDE1234F', this: null, others: [{ unitName: 'Pump Two', address: 'Plot 2, Guntur' }] });
    await settle();
    const card = el.querySelector('[data-before-accept]')!;
    expect(card.querySelector('.zc-ba-head')!.textContent!.trim()).toBe('Checks on this unit · 1 check');
    expect(card.querySelector('[data-check="photos"]')).toBeNull();
  });

  // 2026-12-30 (rules 51 and 52): a "Validation required" document is checked at its source before a Yes.
  it('asks the source and a proof file before Yes, and shows the check on the document', async () => {
    const point = { id: 501, requirementId: 11, optionCode: '1', text: 'Has a fire NOC', actions: ['Get it'], evidences: [{ id: 31, name: 'Fire NOC', mandatory: true, uploaded: false, verified: null }],
      desktop: null, site: null, baseline: null, review1: null, review2: null };
    const doc = { Id: 31, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Fire NOC', ValidationRequired: true, Opened: false, FileUrl: null, NcCount: 0, Screenshots: [],
      CheckAtSource: true, SourceHolds: true, SourceGiven: false, SourceFromExemption: false };
    await open(details({ evidences: [doc], checkpoints: [point] } as Partial<DaDetails>));
    tab('Parameters');
    await settle();
    const card = () => el.querySelector('[data-checkpoint="501"]')!;
    const yes = () => card().querySelector<HTMLButtonElement>('[data-answer="Yes"]')!;
    expect(card().querySelector('[data-evidence-row="doc"]')!.textContent).toContain('Not uploaded by the unit');
    expect(yes().disabled).toBe(true);
    expect(card().querySelector('[data-source-lock]')).toBeTruthy();
    expect(card().querySelector<HTMLButtonElement>('[data-answer="No"]')!.disabled).toBe(false);

    card().querySelector<HTMLButtonElement>('[data-check-source]')!.click();
    await settle();
    const panel = () => el.querySelector('[data-drawer="source-panel"]')!;
    expect(panel().querySelector('[data-source-missing]')).toBeTruthy();
    const save = () => panel().querySelector<HTMLButtonElement>('[data-source-save]')!;
    panel().querySelector<HTMLButtonElement>('[data-verdict="No"]')!.click();
    await settle();
    save().click();
    await settle();
    expect(panel().textContent).toContain('Please enter remarks.');
    panel().querySelector<HTMLButtonElement>('[data-verdict="Yes"]')!.click();
    await settle();
    const source = panel().querySelector<HTMLInputElement>('#scSource')!;
    source.value = 'https://fire.example.gov.in/1';
    source.dispatchEvent(new Event('input'));
    save().click();
    await settle();
    expect(panel().textContent).toContain('Please upload a proof file.');
    const files = panel().querySelector<HTMLInputElement>('#scFiles')!;
    Object.defineProperty(files, 'files', { value: [new File(['x'], 'noc.pdf', { type: 'application/pdf' })] });
    files.dispatchEvent(new Event('change'));
    await settle();
    save().click();
    await settle();
    const req = http.expectOne(BASE + '/evidences/31/validate');
    const body = req.request.body as FormData;
    expect([body.get('IsVerified'), body.get('SourceOfValidation'), body.getAll('Files').length]).toEqual(['Yes', 'https://fire.example.gov.in/1', 1]);
    req.flush({ message: 'ok' });
    await settle();
    http.expectOne(BASE).flush(details({ checkpoints: [point], evidences: [{ ...doc, IsVerified: 'Yes', SourceOfValidation: 'https://fire.example.gov.in/1', Screenshots: ['/s/noc.pdf'], SourceGiven: true }] } as Partial<DaDetails>));
    await settle();
    expect(el.querySelector('[data-drawer="source-panel"]')).toBeNull();
    expect(yes().disabled).toBe(false);
    const row = card().querySelector('[data-source="valid"]')!;
    expect([...row.querySelectorAll('a')].map((a) => a.getAttribute('href'))).toEqual(['https://fire.example.gov.in/1', '/s/noc.pdf']);
  });

  it('shows evidences as PDF chips, tinted once opened', async () => {
    await open(details({
      evidences: [
        ...details().evidences,
        { Id: 32, SectionCode: '1', RequirementCode: '2', EvidenceName: '', ValidationRequired: true, Opened: false, FileUrl: BASE + '/files/x/6662.pdf', Screenshots: [] },
        { Id: 33, SectionCode: '1', RequirementCode: '2', EvidenceName: 'GST', ValidationRequired: true, Opened: true, FileUrl: BASE + '/files/x/7.pdf', IsVerified: 'No',
          SourceOfValidation: 'GST portal', AssessorRemarks: 'Expired', Screenshots: ['/s/1.pdf', '/s/2.pdf'] },
      ],
    }));
    tab('Parameters');
    await settle();
    const opened = el.querySelector<HTMLAnchorElement>('a[href$="Evidences/5551.pdf"]')!;
    expect(opened.querySelector('.pdf-chip')!.classList).toContain('opened');
    expect(opened.querySelector('.pdf-tag')!.textContent).toBe('PDF');
    expect(opened.textContent).toContain('Policy');
    const fresh = el.querySelector<HTMLAnchorElement>('a[href$="/6662.pdf"]')!;
    expect(fresh.querySelector('.pdf-chip')!.classList).not.toContain('opened');
    expect(fresh.textContent).toContain('View PDF');
    // 2026-12-02: a list of chips, the assessor's remark under a chip; the stored verification is not shown (data kept).
    expect(el.querySelectorAll('.zp-doc-list .zp-doc').length).toBe(3);
    expect(el.querySelector('[data-evidence="33"] .zp-ev-remarks')!.textContent).toContain('Expired');
    expect(el.textContent).not.toContain('GST portal');
    expect(el.querySelector('img[src*="pdf-icon"]')).toBeNull();

    // Opening an evidence still records it (the old SaveTimestamp) and reloads.
    fresh.addEventListener('click', (ev) => ev.preventDefault());
    fresh.click();
    await settle();
    const req = http.expectOne(BASE + '/opened');
    expect(req.request.body).toEqual({ type: 'Evidence', id: 32 });
    req.flush({ message: 'ok' });
    await settle();
    http.expectOne(BASE).flush(details());
    await settle();
  });

  // 2026-12-03: a document the Admin does not ask in the ZED MSME app says so; the exemption choice follows the server's canExempt
  // (a flow with a remote / onsite step, before the first final submit) instead of the status alone.
  it('labels documents not asked from the unit and offers the exemption only when the server allows it', async () => {
    await open(details({
      evidences: [{ Id: 34, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Licence', ValidationRequired: false, Opened: false, FileUrl: null, Screenshots: [], NotAsked: true }],
      permissions: { canAssess: true, canFinalSubmit: true, canWithdrawExemption: false, review: NO_REVIEW, canExempt: false },
    }));
    tab('Parameters');
    await settle();
    expect(el.querySelector('[data-evidence="34"] .zp-tag')!.textContent).toContain('Not asked from the unit');
    expect(el.querySelector('input[value="Yes"].option-input.yes')).toBeNull();
  });

  it('offers the exemption to the desktop assessor when the server allows it', async () => {
    await open(details({ permissions: { canAssess: true, canFinalSubmit: true, canWithdrawExemption: false, review: NO_REVIEW, canExempt: true } }));
    tab('Parameters');
    await settle();
    expect(el.textContent).toContain('Exempted from Remote/Site Assessment');
    expect(el.querySelectorAll('.zp-section-note input.option-input').length).toBe(2);
    // 2026-12-15 (the user): the question stands out in its own tinted box.
    expect(el.querySelector('[data-exempt-row]')!.classList).toContain('zd-exempt');
  });

  // 2026-12-15 (the user: the first final remarks and the agency's send back remarks were gone after a resubmit).
  it('shows every final remarks and send back, newest first, instead of only the latest remarks', async () => {
    await open(details({
      remarksTrail: [
        { kind: 'Assessor', at: '2026-12-15T11:56:00', by: null, remarks: 'Second remarks' },
        { kind: 'SentBack', at: '2026-12-15T11:50:00', by: 'QCI Agency', remarks: 'Please recheck 2.3' },
        { kind: 'Assessor', at: '2026-12-15T11:44:00', by: null, remarks: 'First remarks' },
      ],
    }));
    tab('Parameters');
    await settle();
    const entries = [...el.querySelectorAll('[data-trail-entry]')].map((e) => e.textContent ?? '');
    expect(entries.length).toBe(3);
    expect(entries[0]).toContain('Second remarks');
    expect(entries[1]).toContain('Sent back by QCI Agency');
    expect(entries[1]).toContain('Please recheck 2.3');
    expect(entries[2]).toContain('First remarks');
    expect(el.querySelector('.final-remarks')).toBeNull();
  });

  // 2026-12-09 (the user: "When desktop assessor is exempting any parameter, he has to provide verification url and screenshot for the
  // same"): Yes opens the right side panel; the exemption is sent (multipart) only with the URL and a screenshot, then the proof shows.
  it('asks for the verification URL and a screenshot in the side panel before exempting', async () => {
    const perms = { canAssess: true, canFinalSubmit: true, canWithdrawExemption: false, review: NO_REVIEW, canExempt: true };
    await open(details({ permissions: perms }));
    tab('Parameters');
    await settle();
    const yes = el.querySelector<HTMLInputElement>('[data-exempt-yes]')!;
    yes.click();
    await settle();
    expect(yes.checked).toBe(false);
    const panel = () => el.querySelector('[data-drawer="exemption-panel"]');
    expect(panel()!.textContent).toContain('Leadership');
    panel()!.querySelector<HTMLButtonElement>('[data-exemption-save]')!.click();
    await settle();
    expect(panel()!.textContent).toContain('valid verification URL');
    http.expectNone(BASE + '/sections/41/exemption');

    const url = panel()!.querySelector<HTMLInputElement>('#epUrl')!;
    url.value = 'https://www.bis.gov.in/c/1';
    url.dispatchEvent(new Event('input'));
    const shot = new File([new Uint8Array(10)], 'shot.png', { type: 'image/png' });
    const files = panel()!.querySelector<HTMLInputElement>('#epFiles')!;
    Object.defineProperty(files, 'files', { value: [shot], configurable: true });
    files.dispatchEvent(new Event('change'));
    await settle();
    panel()!.querySelector<HTMLButtonElement>('[data-exemption-save]')!.click();
    await settle();
    const req = http.expectOne(BASE + '/sections/41/exemption');
    const body = req.request.body as FormData;
    expect(body.get('IsAssessmentExcempted')).toBe('Yes');
    expect(body.get('Url')).toBe('https://www.bis.gov.in/c/1');
    expect(body.getAll('Files').length).toBe(1);
    req.flush({ message: 'Parameter exempted from Remote/Site Assessment' });
    await settle();
    http.expectOne(BASE).flush(details({
      permissions: perms,
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', ValidationRequired: 1, IsAssessmentExcempted: 'Yes',
        Exemption: { Url: 'https://www.bis.gov.in/c/1', Withdrawn: false, ExemptedBy: 'DAX1', ExemptedOn: '2026-12-09T10:00:00',
          Screenshots: [{ Name: 's.png', Url: BASE + '/files/Uploads/DA/ZEDMSME000001/Bronze/1.Exemption/s.png' }] } }],
    }));
    await settle();
    for (const r of http.match(() => true)) r.flush({});
    await settle();
    expect(panel()).toBeNull();
    expect(el.querySelector('[data-exemption-proof] .xp-url')!.textContent).toContain('https://www.bis.gov.in/c/1');
    expect(el.querySelectorAll('[data-exemption-proof] .xp-thumb').length).toBe(1);
  });

  // 2026-12-14 (the user): the desktop assessor's "eligible for higher level certification" answer on the overview.
  it('shows the assessor\'s higher level eligibility on the overview to the agency', async () => {
    const base = details();
    await open(details({ role: 'Agency', msme: { ...base.msme, EligibleForHigherLevel: 'Yes' },
      permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review: NO_REVIEW } }));
    await settle();
    expect(el.textContent).toContain('Eligible for higher level certification');
  });

  it('lists the parameters with their status and shows the selected one', async () => {
    await open(details({
      sections: [
        { Id: 41, SectionCode: '1', SectionName: 'Leadership', ValidationRequired: 0, IsAssessmentExcempted: null },
        { Id: 42, SectionCode: '2', SectionName: 'Swachh Workplace', ValidationRequired: 0, IsAssessmentExcempted: 'Yes' },
        { Id: 43, SectionCode: '3', SectionName: 'Occupational Safety', ValidationRequired: 0, IsAssessmentExcempted: null },
        { Id: 44, SectionCode: '4', SectionName: 'Quality Management', ValidationRequired: 0, IsAssessmentExcempted: null },
      ],
      requirements: [
        { Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: null, OpenedFlag: true },
        { Id: 12, SectionCode: '2', RequirementCode: '1', Conformance: 'Yes', AssessorRemarks: 'Seen' },
        { Id: 13, SectionCode: '2', RequirementCode: '2', Conformance: null },
        { Id: 14, SectionCode: '3', RequirementCode: '1', Conformance: 'Yes', AssessorRemarks: 'Extinguishers placed\nServiced in May' },
        { Id: 15, SectionCode: '3', RequirementCode: '2', Conformance: 'No', AssessorRemarks: 'No drill held' },
        { Id: 16, SectionCode: '4', RequirementCode: '1', Conformance: 'Yes', AssessorRemarks: 'Seen' },
        { Id: 17, SectionCode: '4', RequirementCode: '2', Conformance: null },
      ],
      options: [
        ...details().options,
        { SectionCode: '2', RequirementCode: '1', OptionCode: '1', OptionName: 'Work area is clean' },
        { SectionCode: '3', RequirementCode: '1', OptionCode: '1', OptionName: 'Fire extinguishers placed' },
      ],
    }));
    tab('Parameters');
    await settle();
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-nav .zp-nav-item'));
    expect(items.map((i) => i.querySelector('.zp-num')!.textContent!.trim())).toEqual(['1', '2', '3', '4']);
    expect(items.map((i) => i.querySelector('.zp-chip')!.textContent!.trim())).toEqual(['Pending', 'Partial', 'No', 'Partial']);
    // Progress: requirements with a conformance out of all. 2026-12-14 (the user): an exempted parameter is assessed at desktop like
    // any other (no "Exempt" chip, not complete until its requirements are decided), as the server's final submit check asks.
    expect(items.map((i) => i.querySelector('.zp-nav-meta')!.textContent!.trim())).toEqual(['0 of 1 requirement', '1 of 2 requirements', '2 of 2 requirements', '1 of 2 requirements']);
    expect(items.map((i) => i.querySelector<HTMLElement>('.zp-bar > span')!.style.width)).toEqual(['0%', '50%', '100%', '50%']);
    expect(el.querySelector('.zp-nav .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters 1 of 4 complete');

    // The first parameter is shown by default, one at a time.
    expect(items[0].classList).toContain('active');
    expect(el.querySelectorAll('.zp-main .zp-req').length).toBe(1);
    expect(el.querySelector('.zp-main')!.textContent).toContain('Has a quality policy');
    expect(el.querySelector('.zp-head .zp-chip')!.textContent!.trim()).toBe('Pending');

    items[2].click();
    await settle();
    const main = el.querySelector('.zp-main')!;
    expect(el.querySelectorAll('.zp-nav .zp-nav-item')[2].classList).toContain('active');
    expect(main.querySelector('.zp-head h5')!.textContent).toContain('Occupational Safety');
    expect(main.querySelector('.zp-head .zp-chip')!.textContent!.trim()).toBe('No');
    expect(Array.from(main.querySelectorAll('.zp-req .zp-code')).map((c) => c.textContent!.trim())).toEqual(['3.1', '3.2']);
    expect(main.textContent).toContain('Fire extinguishers placed');
    expect(main.textContent).not.toContain('Has a quality policy');
    // Each card: status chip in the title row, conformance and assessor remarks in its footer.
    expect(Array.from(main.querySelectorAll('.zp-req .zp-req-title .zp-req-status')).map((c) => c.textContent!.trim())).toEqual(['Yes', 'No']);
    expect(Array.from(main.querySelectorAll('.zp-req .zp-foot .zp-conf .zp-chip')).map((c) => c.textContent!.trim())).toEqual(['Yes', 'No']);
    expect(Array.from(main.querySelectorAll('.zp-req .zp-foot .zp-remarks [data-remark-points]')).map((c) => [...c.querySelectorAll('li')].map((li) => li.textContent!.trim()))).toEqual([['Extinguishers placed', 'Serviced in May'], ['No drill held']]);
  });

  // 2026-12-02 (the user: "Make assessor comment in web as mandatory and in bullets").
  it('counts a decided requirement without remarks as not complete and edits the remarks as points', async () => {
    await open(details({ requirements: [{ ...details().requirements[0], Conformance: 'Yes', AssessorRemarks: null }] }));
    tab('Parameters');
    await settle();
    expect(el.querySelector('.zp-nav .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters 0 of 1 complete');
    const card = el.querySelector('[data-requirement="11"]')!;
    expect(card.querySelector('[data-remarks-required]')!.textContent!.trim()).toBe('Remarks required');
    card.querySelector<HTMLButtonElement>('[data-edit-remarks]')!.click();
    await settle();
    const area = card.querySelector('.brm-edit textarea') as HTMLTextAreaElement;
    expect(area.value).toBe('• ');
    area.value = '• Policy signed\nDisplayed at the gate\n\n';
    area.dispatchEvent(new Event('input'));
    await settle();
    expect(area.value).toBe('• Policy signed\n• Displayed at the gate\n• \n• ');
    card.querySelector<HTMLButtonElement>('[data-save-remarks]')!.click();
    await settle();
    const req = http.expectOne(BASE + '/requirements/11/assessor-remarks');
    expect(req.request.body).toEqual({ remarks: 'Policy signed\nDisplayed at the gate' });
    req.flush({ message: 'Data Updated' });
    await settle();
    http.expectOne(BASE).flush(details({ requirements: [{ ...details().requirements[0], Conformance: 'Yes', AssessorRemarks: 'Policy signed\nDisplayed at the gate' }] }));
    await settle();
    expect(el.querySelector('.zp-nav .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters 1 of 1 complete');
  });

  it('shows an NC round as its parameter list and requirement cards', async () => {
    const ncRound = {
      ncCount: 1, products: [], oldProducts: [], photos: [], assessorRemarks: null, options: [], subOptions: [],
      sections: [
        { Id: 41, SectionCode: '1', SectionName: 'Leadership' },
        { Id: 42, SectionCode: '2', SectionName: 'Safety' },
        { Id: 43, SectionCode: '3', SectionName: 'No NC here' },
      ],
      requirements: [
        { Id: 111, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', Conformance: null, OpenedFlag: true, AssessorRemarks: null },
        { Id: 121, SectionCode: '2', RequirementCode: '1', Conformance: 'Yes', AssessorRemarks: 'Now fine' },
        { Id: 122, SectionCode: '2', RequirementCode: '3', Conformance: 'No', AssessorRemarks: 'Still missing' },
      ],
      evidences: [
        { Id: 901, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Policy v2', NcCount: 1, SyncedDate: 'May 2', FileUrl: BASE + '/files/nc/1.pdf', RequirementMsmeRemarks: 'Uploaded new policy', Opened: false },
        { Id: 902, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Board photo', NcCount: 1, SyncedDate: 'May 2', FileUrl: BASE + '/files/nc/2.jpg', RequirementMsmeRemarks: 'Uploaded new policy', Opened: false },
      ],
    };
    await open(details({
      msme: { ...details().msme, CertificationStatus: 4, NcCount: 1, SecNcCount: 1 },
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: 'No', AssessorRemarks: 'Policy is not signed', OpenedFlag: true }],
      ncRounds: [ncRound],
    }));
    tab('Non-conformances');
    await settle();
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-round .zp-nav-item'));
    // Only the parameters with requirements in the round.
    expect(items.map((i) => i.querySelector('.zp-nav-name')!.textContent!.trim())).toEqual(['Leadership', 'Safety']);
    expect(items.map((i) => i.querySelector('.zp-chip')!.textContent!.trim())).toEqual(['Pending', 'No']);
    expect(el.querySelector('.zp-round .zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('NC1 · 1 of 2 closed');

    const card = el.querySelector('.zp-round .zp-req')!;
    expect(card.querySelector('.zp-req-text')!.textContent!.trim()).toBe('Quality policy');
    // The conversation: the desktop assessor's NC (with the document it was raised on), then the unit's reply.
    const messages = Array.from(card.querySelectorAll<HTMLElement>('[data-nc-log] .zp-nc-entry'));
    expect(messages.map((m) => m.getAttribute('data-from'))).toEqual(['assessor', 'msme']);
    expect(messages[0].textContent).toContain('Policy is not signed');
    expect(messages[0].querySelector<HTMLAnchorElement>('.zp-files a')!.getAttribute('href')).toContain('Evidences/5551.pdf');
    expect(messages[1].getAttribute('data-from')).toBe('msme');
    expect(messages[1].querySelector('.zp-label')!.textContent).toContain('NC1');
    expect(messages[1].querySelector('.zp-label')!.textContent).toContain('May 2');
    expect(messages[1].textContent).toContain('Uploaded new policy');
    expect(messages[1].querySelector('.zp-pics img')!.getAttribute('src')).toBe(BASE + '/files/nc/2.jpg');
    expect(messages[1].querySelector<HTMLAnchorElement>('.zp-files a')!.getAttribute('href')).toBe(BASE + '/files/nc/1.pdf');
    // A picture opens in the preview and is recorded as opened, as before.
    messages[1].querySelector<HTMLButtonElement>('.zp-pic')!.click();
    await settle();
    expect(el.querySelector<HTMLImageElement>('.preview-img')!.getAttribute('src')).toBe(BASE + '/files/nc/2.jpg');
    http.expectOne(BASE + '/opened').flush({ message: 'ok' });
    await settle();
    http.expectOne(BASE).flush(details({ msme: { ...details().msme, CertificationStatus: 4, NcCount: 1, SecNcCount: 1 }, ncRounds: [ncRound] }));
    await settle();
    el.querySelector<HTMLButtonElement>('.modal .btn-close')!.click();
    await settle();
    // The round's conformance is answered in the footer (the response of this round is there).
    expect(card.querySelector<HTMLInputElement>('.zp-foot .zp-conf input[type=button]')!.value).toBe('Validate');

    el.querySelectorAll<HTMLButtonElement>('.zp-round .zp-nav-item')[1].click();
    await settle();
    expect(el.querySelector('.zp-round .zp-head h5')!.textContent).toContain('Safety');
    expect(Array.from(el.querySelectorAll('.zp-round .zp-req .zp-code')).map((c) => c.textContent!.trim())).toEqual(['2.1', '2.3']);
    expect(Array.from(el.querySelectorAll('.zp-round .zp-foot .zp-remarks .zp-row')).map((r) => r.textContent!.trim())).toEqual(['Now fine', 'Still missing']);
    // Decided without a reply row: the assessor's verdict closes the conversation.
    const verdict = el.querySelectorAll('.zp-round .zp-req')[1].querySelector('[data-nc-log] .zp-nc-entry:last-child')!;
    expect(verdict.textContent).toContain('Still missing');
    expect(verdict.querySelector('.zp-chip')!.getAttribute('data-v')).toBe('No');
    // No response of this round for these requirements: no buttons.
    expect(el.querySelector('.zp-round .zp-foot input[type=button]')).toBeNull();
  });

  // 2026-12-19 (the user: "Today's design change for parameter section is also implemented in NC round sections"): an NC round
  // requirement with a checkpoint; the round's row 111 with or without the unit's reply.
  function ncCheckpointData(replied: boolean, answer: { value: 'Yes' | 'Partial' | 'No'; actions: string[]; remarks: string | null } | null = null): DaDetails {
    const cp = (id: number, requirementId: number, desktop: typeof answer) => ({
      id, requirementId, optionCode: '1', text: 'Has a quality policy', actions: ['Write the policy'],
      evidences: [{ id: 31, name: 'Policy', mandatory: true, uploaded: true, verified: null }], desktop, site: null, baseline: null, review1: null, review2: null,
    });
    const evidences = [
      { Id: 901, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Policy v2', NcCount: 1, SyncedDate: 'May 2', FileUrl: BASE + '/files/nc/1.pdf', RequirementMsmeRemarks: 'Uploaded new policy', Opened: true },
      { Id: 902, SectionCode: '1', RequirementCode: '2', EvidenceName: 'Board photo', NcCount: 1, SyncedDate: 'May 2', FileUrl: BASE + '/files/nc/2.jpg', RequirementMsmeRemarks: 'Uploaded new policy', Opened: false },
    ];
    return details({
      msme: { ...details().msme, CertificationStatus: 4, NcCount: 1, SecNcCount: 1 },
      requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '2', Conformance: 'No', AssessorRemarks: 'Policy is not signed', OpenedFlag: true }],
      ncRounds: [{
        ncCount: 1, products: [], oldProducts: [], photos: [], assessorRemarks: null, subOptions: [],
        options: [{ SectionCode: '1', RequirementCode: '2', OptionCode: '1', OptionName: 'Has a quality policy' }],
        sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
        requirements: [{ Id: 111, SectionCode: '1', RequirementCode: '2', RequirementName: 'Quality policy', Conformance: null, OpenedFlag: replied, AssessorRemarks: null }],
        evidences: replied ? evidences : [],
      }],
      checkpoints: [cp(501, 11, { value: 'No', actions: ['Write the policy'], remarks: 'Not signed' }), cp(601, 111, answer)],
    });
  }

  it('keeps an NC round checkpoint waiting until the unit replies', async () => {
    await open(ncCheckpointData(false));
    tab('Non-conformances');
    await settle();
    const row = el.querySelector('.zp-round [data-requirement="111"] [data-checkpoint="601"]')!;
    expect(row.querySelector('[data-tone="nc"] [data-side-badge]')!.textContent!.trim()).toBe('Waiting for the unit');
    expect(row.querySelector('[data-tone="nc"] [data-evidence-cell]')!.textContent).toContain('Not submitted yet. The unit replies in the ZED MSME app.');
    expect(row.querySelector('[data-tone="nc"] [data-side-note]')!.textContent!.trim()).toBe('Opens when the unit submits');
    expect(row.querySelector('[data-tone="nc"] [data-answer]')).toBeNull();
    expect(row.querySelector('[data-cp-status]')!.textContent!.trim()).toBe('Waiting');
  });

  it('shows an NC round requirement with checkpoints as checkpoint rows: the desktop assessment, then the round reply answered on its row', async () => {
    const data = ncCheckpointData;
    await open(data(true));
    tab('Non-conformances');
    await settle();
    const card = el.querySelector('.zp-round [data-requirement="111"]')!;
    expect(card.querySelector('.zp-cps-label')!.textContent!.trim()).toBe('NC checkpoints');
    // No conversation log and no requirement foot: the checkpoint rows hold the reply and the answer.
    expect(card.querySelector('[data-nc-log]')).toBeNull();
    expect(card.querySelector('.zp-foot')).toBeNull();
    const row = card.querySelector('[data-checkpoint="601"]')!;
    expect(row.querySelector('.cpk-num')!.textContent!.trim()).toBe('1.2.1');
    // First the desktop assessment that raised it (plum, its documents, its answer and remarks); never a site part.
    const desk = row.querySelector('[data-tone="desktop"]')!;
    expect(desk.querySelector('.cpk-st-t')!.textContent!.trim()).toBe('Desktop assessment');
    expect(desk.querySelector('a.cpk-view')!.getAttribute('href')).toContain('Evidences/5551.pdf');
    expect(desk.querySelector('[data-answer-chip]')!.textContent!.trim()).toBe('No');
    expect(desk.querySelector('[data-remarks-row]')!.textContent).toContain('Not signed');
    expect(row.querySelector('[data-tone="site"]')).toBeNull();
    // Then the round's reply and review (amber): the unit's files and comment, answered on the row.
    const nc = row.querySelector('[data-tone="nc"]')!;
    expect(nc.querySelector('.cpk-st-t')!.textContent!.trim()).toBe('NC 1 reply and review');
    expect(nc.querySelector('[data-side-badge]')!.textContent!.trim()).toBe('Replied · to review');
    expect([...nc.querySelectorAll('[data-evidence-row]')].map((e) => e.getAttribute('data-evidence-row'))).toEqual(['doc', 'photo']);
    expect(nc.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Uploaded new policy');
    // 2026-12-22 (approved NC review design): the "Conformance by round" box, one row per round, the round under review "now".
    expect([...row.querySelectorAll('[data-cp-history] [data-cp-step]')].map((x) => x.querySelector('[data-step-name]')!.textContent!.trim() + ': '
      + x.querySelector('[data-step-value]')!.textContent!.trim())).toEqual(['Desktop assessment: No', 'NC 1 · now: To review']);
    expect(row.querySelector('[data-cp-status]')!.textContent!.trim()).toBe('To review');
    // 2026-12-22 (migration 0264): Yes / Partial / No stay locked until both files of the reply are opened.
    expect([...nc.querySelectorAll<HTMLButtonElement>('[data-answer]')].every((b) => b.disabled)).toBe(true);
    expect(nc.querySelector('[data-view-lock]')!.textContent!.trim()).toBe('Open all evidences to answer conformance (0 of 2 opened)');

    // A picture of the reply opens large and is recorded as opened, as the old list did, and as viewed by this assessor.
    nc.querySelector<HTMLButtonElement>('[data-evidence-row="photo"] .cpk-view')!.click();
    await settle();
    expect(el.querySelector<HTMLImageElement>('.preview-img')!.getAttribute('src')).toBe(BASE + '/files/nc/2.jpg');
    const viewed = http.expectOne(BASE + '/nc-viewed');
    expect(viewed.request.body).toEqual({ kind: 'evidence', id: 902 });
    viewed.flush({ message: 'Saved' });
    http.expectOne(BASE + '/opened').flush({ message: 'ok' });
    await settle();
    // The policy was opened earlier (the server's list): 2 of 2, the answer opens.
    http.expectOne(BASE).flush({ ...data(true), ncViewed: { evidences: [901], photos: [] } });
    await settle();
    const nc2 = el.querySelector('.zp-round [data-checkpoint="601"] [data-tone="nc"]')!;
    expect(nc2.querySelector('[data-view-lock]')).toBeNull();
    expect(nc2.querySelectorAll('[data-viewed]').length).toBe(2);
    el.querySelector<HTMLButtonElement>('.modal .btn-close')!.click();
    await settle();

    el.querySelector<HTMLButtonElement>('.zp-round [data-checkpoint="601"] [data-tone="nc"] [data-answer="Yes"]')!.click();
    await settle();
    const req = http.expectOne(BASE + '/requirements/111/checkpoints/601');
    expect(req.request.body).toEqual({ answer: 'Yes', actions: [], remarks: null });
    req.flush({ message: 'Data Updated', conformance: 'Yes' });
    await settle();
    http.expectOne(BASE).flush(data(true, { value: 'Yes', actions: [], remarks: null }));
    await settle();
    expect(el.querySelector('.zp-round [data-checkpoint="601"] [data-cp-status]')!.textContent!.trim()).toBe('Closed');
  });

  // 2026-12-21: the ZED MSME app replies per checkpoint (live photos and a comment); an older reply stays per requirement.
  it('shows a checkpoint\'s own NC reply (photos and comment) on its card; a checkpoint without one keeps the requirement reply', async () => {
    const base = ncCheckpointData(true);
    const cp2 = (id: number, requirementId: number, desktop: { value: 'No'; actions: string[]; remarks: string | null } | null) => ({
      id, requirementId, optionCode: '2', text: 'Policy is displayed', actions: [], evidences: [], desktop, site: null, baseline: null, review1: null, review2: null,
    });
    const photo = (n: number) => ({ url: BASE + `/files/nc/cp/${n}.jpg`, takenAt: '2026-12-20T10:15:00', latitude: 28.6, longitude: 77.2 });
    await open({
      ...base,
      checkpoints: [...base.checkpoints!, cp2(502, 11, { value: 'No', actions: [], remarks: null }), cp2(602, 111, null)],
      ncCheckpointReplies: [
        // Checkpoint 1 in round 1: codes trimmed, case ignored and "01" the same as "1".
        { ncCount: 1, sectionCode: ' 1 ', requirementCode: '2', optionCode: '01', comment: 'Signed policy on the wall', repliedOn: '2026-12-20T10:16:00', photos: [photo(1), photo(2)] },
        // Another round and another requirement: not this card's.
        { ncCount: 2, sectionCode: '1', requirementCode: '2', optionCode: '2', comment: 'Round 2 reply', repliedOn: null, photos: [photo(3)] },
        { ncCount: 1, sectionCode: '1', requirementCode: '3', optionCode: '2', comment: 'Other requirement', repliedOn: null, photos: [photo(4)] },
      ],
    });
    tab('Non-conformances');
    await settle();
    const own = el.querySelector('.zp-round [data-checkpoint="601"] [data-tone="nc"]')!;
    const names = (side: Element) => [...side.querySelectorAll('[data-evidence-row] .cpk-evn b')].map((b) => b.textContent!.trim());
    // Its photos first, then the requirement's reply files (every checkpoint's photos together), tagged as such.
    expect(names(own)).toEqual(['Photo 1', 'Photo 2', 'Policy v2', 'Board photo']);
    expect([...own.querySelectorAll('[data-evidence-row]')].map((e) => e.getAttribute('data-evidence-row'))).toEqual(['photo', 'photo', 'doc', 'photo']);
    expect(own.querySelectorAll('.cpk-tag')[0].textContent!.trim()).toBe('All checkpoints of the requirement');
    expect(own.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Signed policy on the wall');
    // The photo opens large; it is not an MsmeEvidences row, so nothing is recorded as opened.
    own.querySelector<HTMLButtonElement>('[data-evidence-row="photo"] .cpk-view')!.click();
    await settle();
    expect(el.querySelector<HTMLImageElement>('.preview-img')!.getAttribute('src')).toBe(BASE + '/files/nc/cp/1.jpg');
    expect(http.match(BASE + '/opened').length).toBe(0);
    el.querySelector<HTMLButtonElement>('.modal .btn-close')!.click();
    await settle();

    // Checkpoint 2 has no reply of its own in round 1: the requirement's files and comment as before.
    const old = el.querySelector('.zp-round [data-checkpoint="602"] [data-tone="nc"]')!;
    expect(names(old)).toEqual(['Policy v2', 'Board photo']);
    expect(old.querySelector('.cpk-tag')).toBeNull();
    expect(old.querySelector('[data-side-comment]')!.textContent!.trim()).toBe('Uploaded new policy');
  });

  // 2026-12-17 (certification test): the agency's review of a case with NCs was offered on the Parameters tab only.
  it('offers the agency review on the Non-conformances tab too', async () => {
    const review = { editRemarks: true, finalSubmit: true, sendBack: true, reject: false, any: true };
    const ncRound = {
      ncCount: 1, products: [], oldProducts: [], photos: [], assessorRemarks: null, options: [], subOptions: [],
      sections: [], requirements: [], evidences: [],
    };
    await open(details({
      role: 'Agency',
      msme: { ZedId: 'ZEDMSME000001', CertificationStatus: 5, NcCount: 1, SecNcCount: 1 },
      ncRounds: [ncRound],
      permissions: { canAssess: false, canFinalSubmit: false, canWithdrawExemption: false, review },
    }));
    tab('Non-conformances');
    await settle();
    const bar = el.querySelector<HTMLElement>('[data-nc-review]')!;
    const labels = Array.from(bar.querySelectorAll<HTMLInputElement | HTMLButtonElement>('input[type=button], button'))
      .map((b) => (b instanceof HTMLInputElement ? b.value : b.textContent!.trim()));
    expect(labels).toContain('Final Submit');
    expect(labels).toContain('Send Back to Assessor');
  });

  it('shows no agency review on the Non-conformances tab without review actions', async () => {
    const ncRound = {
      ncCount: 1, products: [], oldProducts: [], photos: [], assessorRemarks: null, options: [], subOptions: [],
      sections: [], requirements: [], evidences: [],
    };
    await open(details({ msme: { ...details().msme, CertificationStatus: 4, NcCount: 1, SecNcCount: 0 }, ncRounds: [ncRound] }));
    tab('Non-conformances');
    await settle();
    expect(el.querySelector('[data-nc-review]')).toBeNull();
  });

  it('shows the NC round raised only on App Forms fields, with its Final Submit', async () => {
    // No section in the round (SecNcCount stays 0): the round's tab still shows, as the place of its Final Submit.
    const ncRound = {
      ncCount: 1, products: [], oldProducts: [], photos: [], assessorRemarks: null, options: [], subOptions: [],
      sections: [], requirements: [], evidences: [],
    };
    await open(details({ msme: { ...details().msme, CertificationStatus: 4, NcCount: 1, SecNcCount: 0 }, ncRounds: [ncRound] }));
    tab('Non-conformances');
    await settle();
    expect(el.textContent).toContain('Basic Information fields found not valid are checked again on the Basic Information tab.');
    expect(Array.from(el.querySelectorAll<HTMLInputElement>('.submit-bar input[type=button]')).map((b) => b.value)).toContain('Final Submit');
  });

  it('names an NC round raised at the site assessment and links its site assessor to the site assessment page', async () => {
    // 2026-12-01 (the owner: "NC 1 OPEN" on a remote Bronze and no NC to review).
    await open(details({ msme: { ...details().msme, CertificationStatus: 14, NcCount: 1, Nc1Status: 2, SiteNcRound: 1, SiteNcLink: true } }));
    const note = el.querySelector('[data-site-nc]')!;
    expect(note.textContent).toContain('The MSME has answered NC 1, raised at the site assessment.');
    expect(note.querySelector('a')!.getAttribute('href')).toBe('/staff/remote/ZEDMSME000001/Bronze');
    expect(note.querySelector('a')!.textContent!.trim()).toBe('Review NC 1');
  });

  it('names a waiting site NC round without a link for a user who is not its site assessor', async () => {
    await open(details({ msme: { ...details().msme, CertificationStatus: 14, NcCount: 2, Nc2Status: 1, SiteNcRound: 2, SiteNcLink: false } }));
    const note = el.querySelector('[data-site-nc]')!;
    expect(note.textContent).toContain('NC 2 was raised at the site assessment and waits for the MSME.');
    expect(note.querySelector('a')).toBeNull();
  });

  it('marks a parameter Partial while only some checkpoints are answered', async () => {
    const checkpoints = [
      { id: 501, requirementId: 11, optionCode: '1', text: 'Has a quality policy', actions: [], evidences: [],
        desktop: { value: 'Partial' as const, actions: ['Write the policy'], remarks: 'Draft only' }, site: null, baseline: null, review1: null, review2: null },
    ];
    await open(details({ checkpoints }));
    tab('Parameters');
    await settle();
    expect(el.querySelector('.zp-nav-item .zp-chip')!.textContent!.trim()).toBe('Partial');
    const row = el.querySelector('[data-checkpoint="501"]')!;
    expect(row.querySelector('[data-answer="Partial"]')!.classList).toContain('on');
    // No Admin actions for this checkpoint: its remark is shown under it.
    expect((row.querySelector('[data-remark-box] textarea') as HTMLTextAreaElement).value).toBe('Draft only');
  });

  it('explains a record that is not visible to the user', async () => {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'Bronze');
    await settle();
    flushConfig();
    http.expectOne(BASE).flush({ title: 'Not Found' }, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('not allotted to you');
  });

  it('does not call the API for an invalid address', async () => {
    fixture.componentRef.setInput('zedId', '../x');
    fixture.componentRef.setInput('certification', 'Platinum');
    await settle();
    flushConfig();
    http.expectNone((r) => r.url.startsWith('/api/staff/assessment'));
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Invalid request.');
  });

  // 2026-11-21 (Assessor UI audit: the details were asked twice on every load): a second load while the first is on its way shares it.
  it('asks the details once when a second load starts before the first answer', async () => {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'Bronze');
    await settle();
    flushConfig();
    (fixture.componentInstance as unknown as { refresh(): void }).refresh();
    await settle();
    http.expectOne(BASE).flush(details());
    await settle();
    expect(el.textContent).toContain('ZEDMSME000001');
    // A later Refresh reads them again.
    (fixture.componentInstance as unknown as { refresh(): void }).refresh();
    await settle();
    http.expectOne(BASE).flush(details());
    await settle();
  });

  // 2026-11-21 (Assessor UI audit): "Click on the site exterior photos to validate" only while the assessor can assess.
  it('has no site photos note on the assessor\'s screen (it was in "Before you accept", removed 2026-12-14 by the user)', async () => {
    await open(details());
    expect(el.querySelector('zed-text[key="staff.assessment.desktop.validateNote.sitePhotos"]')).toBeNull();
  });

  it('opens the site assessment page of a desktop + onsite case once its desktop part is done (2026-12-03)', async () => {
    const base = details();
    await open(details({ msme: { ...base.msme, AssessmentFlow: 'DesktopOnsite', CompletedOn: 'December 2, 2026', CertificationStatus: 13 } }));
    expect(el.querySelector('a.site-details-link')!.getAttribute('href')).toBe('/staff/assessment/sa-details/ZEDMSME000001/Bronze');
  });

  it('has no site assessment link for a desktop-only case', async () => {
    const base = details();
    await open(details({ msme: { ...base.msme, AssessmentFlow: 'Desktop', CompletedOn: 'December 2, 2026' } }));
    expect(el.querySelector('a.site-details-link')).toBeNull();
  });
});

describe('DaDetailsPage (surveillance ESG tab)', () => {
  it('numbers the ESG questions and the tabs as the surveillance page did', async () => {
    await TestBed.configureTestingModule({
      imports: [DaDetailsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: 'surveillance' }],
    }).compileComponents();
    const fixture = TestBed.createComponent(DaDetailsPage);
    const http = TestBed.inject(HttpTestingController);
    const el: HTMLElement = fixture.nativeElement;
    const settle = async () => {
      fixture.detectChanges();
      await new Promise((r) => setTimeout(r));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    fixture.componentRef.setInput('zedId', 'ZEDMSME000001');
    fixture.componentRef.setInput('certification', 'Bronze');
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: '' });
    http.expectOne(BASE).flush(
      details({
        esgCheckList: [
          { Code: 'E1', CheckListType: 'ESG', Question: 'Waste segregated?', Answer: 'Yes', IfYesQuestion: 'How often?', IfYesAnswer: 'Daily' },
          { Code: 'E2', CheckListType: 'ESG', Question: 'Rain water harvesting?', Answer: 'Not Applicable' },
          { Code: '18', CheckListType: 'SOCIAL/OHS', Question: 'First aid kit?', Answer: 'No', IfNoQuestion: 'Planned by?', IfNoAnswer: 'March 2027' },
          { Code: '20', CheckListType: 'SOCIAL/OHS', Question: 'Fire exits marked?', Answer: 'Yes' },
        ],
      }),
    );
    await settle();
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-link')).find((b) => b.textContent?.trim() === 'ESG compliance')!.click();
    await settle();

    expect(el.querySelector('.numberCircle')!.textContent!.trim()).toBe('3');
    // 2026-12-02 (approved redesign): a card per check list (today's names), no table. 2026-12-14 (the user): the assessor gets
    // no count tiles or filter chips (esg-checklists.spec.ts covers them).
    expect(el.querySelector('zed-esg-checklists table')).toBeNull();
    expect(el.querySelector('.ze-tiles')).toBeNull();
    expect(el.querySelector('.ze-chips')).toBeNull();
    const cards = [...el.querySelectorAll('.ze-card')];
    expect(cards.map((c) => c.querySelector('.ze-title')!.textContent!.trim())).toEqual(['ESG Check List', 'Social/OHS Check List']);
    expect(cards.map((c) => c.querySelector('.ze-count')!.textContent!.trim())).toEqual(['2 questions', '2 questions']);
    // 2026-11-21 (Assessor UI audit): numbered by position, not by the stored code (which skipped 19).
    expect([...cards[1].querySelectorAll('.ze-no')].map((n) => n.textContent!.trim())).toEqual(['1', '2']);
    // The answer as a chip (Not Applicable as "Not applicable"); answered follow-ups under their question, coloured by kind.
    expect([...cards[0].querySelectorAll('.ze-a')].map((a) => [a.textContent!.trim(), a.className.match(/ze-a-(\w+)/)![1]])).toEqual([['Yes', 'yes'], ['Not applicable', 'na']]);
    const yes = cards[0].querySelector('[data-follow="yes"]')!;
    expect(yes.textContent!.replace(/\s+/g, ' ').trim()).toBe('If yes · How often? Daily');
    expect(cards[1].querySelector('[data-follow="no"]')!.classList).toContain('ze-follow-no');
    expect(cards[1].querySelectorAll('[data-follow]').length).toBe(1);
    expect(el.querySelectorAll('.ze-row').length).toBe(4);
    expect(el.querySelector('.tab-title h4')!.textContent!.trim()).toBe('ESG compliance');
    for (const r of http.match((req) => req.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    flushBasicInfo(http);
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    http.verify();
  });
});

describe('submitToast (2026-12-17, certification e2e: only "Data Updated")', () => {
  it('says what the desktop final submit did', () => {
    expect(submitToast(4, 1, false, 0)).toBe('NC 1 raised to the unit');
    expect(submitToast(4, 2, true, 1)).toBe('NC 2 raised to the unit');
    expect(submitToast(7, 1, true, 1)).toBe('NC replies reviewed; the case went to partial rejection');
    expect(submitToast(5, 1, true, 1)).toBe('NC replies reviewed; the case went to the agency’s quality check');
    expect(submitToast(6, 1, true, 1)).toBe('NC replies reviewed');
    expect(submitToast(5, 0, false, 0)).toBe('Desktop verification submitted to the agency');
  });
});
