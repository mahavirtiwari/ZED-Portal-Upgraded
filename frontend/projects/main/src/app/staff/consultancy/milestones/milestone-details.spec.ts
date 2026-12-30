import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { carriedCheckpoint, carriedRequirement, MilestoneDetailsPage } from './milestone-details';
import { MilestoneDetails } from './milestones.api';

const API = '/api/consultancy/milestones/ZEDMSME000836/Silver';
const FILES = API + '/files/';

function details(overrides: Partial<MilestoneDetails> = {}): MilestoneDetails {
  return {
    zedId: 'ZEDMSME000836',
    certification: 'Silver',
    milestone: 1,
    status: 13,
    party: 'Lead',
    role: 'DesktopAssessor',
    milestones: [{ NcCount: 1, CertificationStatus: 13, PUnitName: 'ACME', CertificationBodyUserId: 'ZEDCO0001', AgencyName: 'CO One', SiteAssessorId: 'ZEDCC0015' }],
    coConsultants: [{ userId: 'ZEDCC1019', submitted: false, submittedOn: null }],
    allotments: [],
    sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership' }],
    requirements: [
      { Id: 11, SectionCode: '1', RequirementCode: '1', SaConformance: 'Partial', BaselineRemarks: 'old remarks', Editable: true, Photos: [] },
    ],
    options: [],
    subOptions: [],
    bullets: [{ id: 501, requirementId: '11', reqType: 'BaselineDiagnostic', text: 'gap one', ncCount: 1, editable: true }],
    zedTrainings: [{ Id: 31, TrainingTopic: 'ZED', Remarks: 'done', NcCount: 1, Editable: false }],
    zedTrainingPhotos: [],
    handholdingTrainings: [],
    handholdingTrainingPhotos: [],
    basicInformation: [],
    openMeetings: [],
    closeMeetings: [],
    siteExterior: [],
    siteTour: [
      { id: 1, name: 'Shop floor', url: FILES + 'consultancymobileapi/SaPhotos/ZEDMSME000836/Silver/SiteTour/1.jpg', createdDate: null, ncCount: 1, assessorId: null },
      { id: 2, name: 'Foreign', url: null, createdDate: null, ncCount: 1, assessorId: null },
    ],
    selfies: [],
    attendance: [],
    attendanceConsultants: [],
    locations: [],
    zedLocation: null,
    permissions: {
      canEdit: true, editableFields: ['BaselineRemarks', 'EstimatedTimeInDays', 'HActionPlanRemarks', 'Intervention', 'InterventionRemarks'],
      canEditBullets: true, canConsultantFinalSubmit: true, canCoFinalSubmit: false, canSendBack: false,
      canEditFinalComments: false,
    },
    ...overrides,
  };
}

describe('MilestoneDetailsPage', () => {
  let fixture: ComponentFixture<MilestoneDetailsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function button(label: string): HTMLInputElement | HTMLButtonElement | undefined {
    return Array.from(el.querySelectorAll<HTMLInputElement | HTMLButtonElement>('input[type=button], button')).find(
      (b) => (b instanceof HTMLInputElement ? b.value : b.textContent?.trim() || b.getAttribute('aria-label')) === label,
    );
  }

  /** Picks a parameter in the parameters list. */
  async function expand(section: string) {
    Array.from(el.querySelectorAll<HTMLElement>('.zp-nav-item')).find((h) => h.textContent?.includes(section))!.click();
    await settle();
  }

  async function tab(label: string) {
    Array.from(el.querySelectorAll<HTMLButtonElement>('.nav-link')).find((b) => b.textContent?.trim() === label)!.click();
    await settle();
  }

  function type(selector: string, value: string) {
    const input = el.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  async function open(data: MilestoneDetails) {
    fixture.componentRef.setInput('zedId', 'ZEDMSME000836');
    fixture.componentRef.setInput('certification', 'silver');
    await settle();
    http.expectOne(API).flush(data);
    await settle();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MilestoneDetailsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(MilestoneDetailsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
  });

  afterEach(() => {
    // 2026-12-02: the overview's "Same PAN units" chip asks for the unit's PAN group.
    for (const r of http.match((q) => q.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease') || req.url.endsWith('/final-submit/summary'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    // 2026-12-17: whether this sign-in may open handholding case studies.
    for (const r of http.match('/api/staff/case-study/available')) r.flush({ available: false });
    // A page opened by a signed-in CO also asks for the unit's quality observations (not part of these tests).
    for (const r of http.match((q) => q.url.startsWith('/api/staff/quality-observations/'))) r.flush(null, { status: 404, statusText: 'Not Found' });
    http.verify();
  });

  // 2026-12-17: the handholding case study once Milestone 3 is complete, for a sign-in Admin lets open it (the CO, the admins).
  /** A page opened by a CO: it asks whether case studies open for this sign-in. */
  function asCo() {
    fixture.destroy();
    TestBed.inject(AuthService).setUser({ userId: 'ZEDCO0001', userName: 'CO One', roleId: 2, role: 'Agency', subRoles: [] });
    fixture = TestBed.createComponent(MilestoneDetailsPage);
    el = fixture.nativeElement;
  }

  it('offers the case study once Milestone 3 is complete', async () => {
    asCo();
    http.expectOne('/api/staff/case-study/available').flush({ available: true });
    const rows = [1, 2].map((n) => ({ NcCount: n, CertificationStatus: 100, PUnitName: 'ACME', CertificationBodyUserId: 'ZEDCO0001', AgencyName: 'CO One' }));
    await open(details({ milestone: 3, status: 16, milestones: [...rows, { ...rows[0], NcCount: 3, CertificationStatus: 16 }] }));
    const link = el.querySelector('[data-case-study]') as HTMLAnchorElement;
    expect(link.getAttribute('href')).toBe('/staff/report/case-study/Silver/ZEDMSME000836');
    expect(link.target).toBe('_blank');
  });

  it('has no case study before Milestone 3 is complete, nor on a consultant\'s page (which does not ask)', async () => {
    asCo();
    http.expectOne('/api/staff/case-study/available').flush({ available: true });
    await open(details({ milestones: [{ NcCount: 3, CertificationStatus: 15, PUnitName: 'ACME' }] }));
    expect(el.querySelector('[data-case-study]')).toBeNull();
    // The beforeEach page has no CO signed in: no question asked.
    expect(http.match('/api/staff/case-study/available').length).toBe(0);
  });

  // 2026-12-26 (consultant audit): as the assessor's page, "Before you accept" is not for a case the consultant already works on.
  it('has no "Before you accept" on the consultants\' own page', async () => {
    for (const [party, shown] of [['Lead', false], ['CoConsultant', false], ['Viewer', true]] as const) {
      fixture.destroy();
      fixture = TestBed.createComponent(MilestoneDetailsPage);
      el = fixture.nativeElement;
      await open(details({ party }));
      expect(!!el.querySelector('zed-before-accept')).toBe(shown);
    }
  });

  it('shows the milestone and only authorised photo addresses', async () => {
    await open(details());
    expect(el.textContent).toContain('Milestone 1');
    expect(el.querySelector('[data-card="milestone-1"]')!.textContent).toContain('CO One');
    await tab('Site Tour');
    const images = Array.from(el.querySelectorAll<HTMLImageElement>('.tab-pane img'));
    expect(images.map((i) => i.getAttribute('src'))).toEqual([FILES + 'consultancymobileapi/SaPhotos/ZEDMSME000836/Silver/SiteTour/1.jpg']);
    expect(el.textContent).toContain('Photo not available');
  });

  it('edits an allow-listed requirement field and reloads', async () => {
    await open(details());
    await tab('Parameters');
    // The first parameter is shown.
    expect(el.querySelector('[data-requirement]')).not.toBeNull();
    await expand('Leadership');
    expect(el.textContent).toContain('Milestone 1 · Baseline diagnostic study');
    // Progress reviews are a "not reached yet" line before the section reaches milestone 2 (2026-12-14 design).
    expect(el.querySelector('[data-ms-panel="review-2"]')!.textContent).toContain('Milestone 2 · Progress Review 1: not reached yet.');
    expect(el.querySelector('section[data-ms-panel="review-2"]')).toBeNull();
    el.querySelector<HTMLInputElement>('input[aria-label="Edit Baseline Diagnostic Remarks"]')!.click();
    await settle();
    type('textarea', 'new remarks');
    await settle();
    button('Update')!.click();
    await settle();
    const req = http.expectOne(API + '/requirements/11');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ field: 'BaselineRemarks', value: 'new remarks' });
    req.flush({ message: 'Updated.' });
    await settle();
    http.expectOne(API).flush(details());
    await settle();
    expect(el.textContent).toContain('Updated.');
  });

  // 2026-12-24 (the user): "conformance for milestone 1, then each activity completed for milestone 2 and 3".
  it('shows each milestone\'s own result on the parameter', async () => {
    await open(details({
      milestone: 2,
      sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', NcCount: 1 }],
      requirements: [
        { Id: 11, SectionCode: '1', RequirementCode: '1', SaConformance: 'No', IsProposedActivityCompleted: 'Yes', Editable: true, Photos: [] },
        { Id: 12, SectionCode: '1', RequirementCode: '2', SaConformance: 'Yes', IsProposedActivityCompleted: 'Yes', Editable: true, Photos: [] },
      ],
    }));
    await tab('Parameters');
    const text = (n: Element) => Array.from(n.querySelectorAll('span')).map((x) => x.textContent!.trim()).join(' ') || n.textContent!.trim();
    expect(Array.from(el.querySelectorAll('.zp-head [data-result-milestone]')).map(text)).toEqual(['Milestone 1 conformance No', 'Milestone 2 activity completed Yes']);
    expect(Array.from(el.querySelectorAll('.zp-nav-item [data-nav-milestone]')).map(text)).toEqual(['M1 No', 'M2 Yes']);
  });

  it('lists the parameters with their status and shows the selected one as requirement cards', async () => {
    await open(details({
      sections: [
        { Id: 41, SectionCode: '1', SectionName: 'Leadership', NcCount: 1 },
        { Id: 42, SectionCode: '2', SectionName: 'Safety', NcCount: 2 },
        { Id: 43, SectionCode: '3', SectionName: 'Swachh', IsAssessmentExcempted: 'Yes' },
      ],
      requirements: [
        { Id: 11, SectionCode: '1', RequirementCode: '1', SaConformance: 'Partial', Editable: true, Photos: [] },
        { Id: 12, SectionCode: '2', RequirementCode: '1', SaConformance: 'Yes', Editable: true, Photos: [] },
        { Id: 13, SectionCode: '2', RequirementCode: '2', SaConformance: 'Yes', Editable: true, Photos: [] },
        { Id: 14, SectionCode: '3', RequirementCode: '1', SaConformance: null, Editable: true, Photos: [] },
      ],
    }));
    await tab('Parameters');
    const items = Array.from(el.querySelectorAll<HTMLButtonElement>('.zp-nav-item'));
    expect(items.map((i) => i.querySelector('.zp-chip')!.textContent!.trim())).toEqual(['Partial', 'Yes', 'Exempt']);
    expect(items.map((i) => i.querySelector('.zp-nav-meta')!.textContent!.trim())).toEqual(['1 of 1 requirement', '2 of 2 requirements', 'Exempted']);
    // 2026-12-17 (handholding test): a Partial answer is done on the milestones (it showed "0 of 1 requirement").
    expect(el.querySelector('.zp-nav-head')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Parameters · 3 of 3 complete');
    // 2026-12-14 (approved design): one result per requirement, M1 › M2 › M3 in its head; the milestone panels one below the other.
    expect(Array.from(el.querySelectorAll('.zp-main .zp-req [data-trail] .zp-chip')).map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['M1 Partial', 'M2 –', 'M3 –']);
    expect(el.querySelector('.zp-main .zp-foot')).toBeNull();
    expect(Array.from(el.querySelectorAll('.zp-main section.mp-panel .cpk-st-h span')).map((h) => h.textContent!.trim())).toEqual([
      'Milestone 1 · Baseline diagnostic study', 'Milestone 1 · Handholding action plan', 'Milestone 1 · Technology intervention',
    ]);

    items[1].click();
    await settle();
    expect(el.querySelector('.zp-head h5')!.textContent).toContain('Safety');
    expect(Array.from(el.querySelectorAll('.zp-main .zp-req .zp-code')).map((c) => c.textContent!.trim())).toEqual(['2.1', '2.2']);
    // The section reached milestone 2: its progress review block is shown.
    expect(el.querySelector('.zp-main section[data-ms-panel="review-2"] .cpk-st-h')!.textContent).toContain('Milestone 2 · Progress Review 1');
    expect(el.querySelector('.zp-main section[data-ms-panel="review-3"]')).toBeNull();
  });

  it('answers the baseline checkpoints in place inside the Basic Diagnostic Study (2026-11-16)', async () => {
    const checkpoint = {
      id: 801, requirementId: 11, optionCode: '1', text: 'Written quality policy', actions: ['Write the policy', 'Display it'],
      evidences: [{ id: 91, name: 'Policy document', mandatory: true, uploaded: false, verified: null }],
      desktop: null, site: null, baseline: null, review1: null, review2: null,
    };
    const options = [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Written quality policy' }];
    await open(details({ options, checkpoints: [checkpoint], checkpointStage: 'Baseline' }));
    await tab('Parameters');
    await expand('Leadership');
    // No pop-up: the checkpoints sit in the baseline block.
    expect(el.querySelector('.modal')).toBeNull();
    expect(el.querySelector('.mp-m1 [data-checkpoints-inline]')).not.toBeNull();
    // Handholding has no per-evidence uploads: the evidence is listed to look at.
    expect(el.querySelector('zed-checkpoint-dialog')!.textContent).toContain('Evidence to see');
    el.querySelector<HTMLInputElement>('section[data-checkpoint="1"] input[value=No]')!.click();
    await settle();
    el.querySelectorAll<HTMLInputElement>('section[data-checkpoint="1"] input[type=checkbox]')[1].click();
    await settle();
    el.querySelector<HTMLInputElement>('zed-checkpoint-dialog input[value="Save Checkpoints"]')!.click();
    await settle();
    const req = http.expectOne(API + '/requirements/11/checkpoints');
    expect(req.request.body).toEqual({ answers: [{ id: 801, answer: 'No', actions: ['Display it'], remarks: null }], remarks: null });
    req.flush({ message: 'Saved. 1 action added to the Handholding Action Plan.' });
    await settle();
    http.expectOne(API).flush(details({ options, checkpointStage: 'Baseline', checkpoints: [{ ...checkpoint, baseline: { value: 'No', actions: ['Display it'], remarks: null } }] }));
    await settle();
    expect(el.textContent).toContain('1 action added to the Handholding Action Plan');
    expect(el.querySelector<HTMLInputElement>('section[data-checkpoint="1"] input[value=No]')!.checked).toBe(true);
  });

  it('shows a viewer the checkpoints read-only, without the editor', async () => {
    const checkpoint = { id: 801, requirementId: 11, optionCode: '1', text: 'Policy', actions: [], evidences: [], desktop: null, site: null, baseline: null, review1: null, review2: null };
    await open(details({ checkpoints: [checkpoint], checkpointStage: null }));
    await tab('Parameters');
    await expand('Leadership');
    expect(el.querySelector('[data-checkpoints-inline]')).toBeNull();
    expect(el.querySelector('.mp-cps')).not.toBeNull();
  });

  it('shows each milestone section as its own panel: checkpoint cards, gaps, action items with their checkpoint, remarks as bullets (2026-12-14)', async () => {
    const checkpoint = { id: 801, requirementId: 11, optionCode: '1', text: 'Policy', actions: ['Write the policy'],
      evidences: [{ id: 91, name: 'Policy document', mandatory: true, uploaded: false, verified: null }], desktop: null, site: null,
      baseline: { value: 'No' as const, actions: ['Write the policy'], remarks: 'Not written\nNot displayed' }, review1: null, review2: null };
    const options = [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Written quality policy' }];
    const base = details();
    await open(details({
      options, checkpoints: [checkpoint], checkpointStage: null,
      requirements: [{ ...base.requirements[0], SaConformance: 'No', HActionPlanRemarks: 'First\nSecond', BaselineDate: 'December 01, 2026 04:10 PM',
        Photos: [{ id: 5, name: 'Site photo', url: '/p/1.jpg', createdDate: 'December 01, 2026 12:35 PM', ncCount: 1, assessorId: null },
          { id: 6, name: 'BaselineDiagnosticStudy', url: '/p/2.jpg', createdDate: 'December 01, 2026 12:36 PM', ncCount: 1, assessorId: null }] }],
      bullets: [{ id: 1, requirementId: '11', reqType: 'HandholdingActionPlan', text: 'Write the policy', ncCount: 1, editable: false },
        { id: 2, requirementId: '11', reqType: 'BaselineDiagnostic', text: 'No policy', ncCount: 1, editable: false }],
    }));
    await tab('Parameters');
    await expand('Leadership');
    const diag = el.querySelector('section[data-ms-panel="diagnostic"]')!;
    expect(diag.querySelector('.cpk-st-h')!.textContent).toContain('Submitted 01 Dec 2026, 04:10 PM');
    const card = diag.querySelector('[data-ms-checkpoint]')!;
    expect(card.querySelector('.cpk-num')!.textContent!.trim()).toBe('1.1.1');
    expect(card.querySelector('.cpk-text')!.textContent!.trim()).toBe('Written quality policy');
    const rows = Array.from(card.querySelectorAll('.cpk-evr')).map((r) => r.textContent!.replace(/\s+/g, ' ').trim());
    // 2026-12-14 (the user: "Please only show the submitted evidence"): the evidence not uploaded is not listed.
    expect(rows.some((r) => r.includes('Policy document'))).toBe(false);
    expect(rows[0]).toContain('Site photo');
    // 2026-12-26: the app's own code is not shown as the photo's name.
    expect(rows[1]).toContain('Photo taken on site');
    expect(rows[1]).not.toContain('BaselineDiagnosticStudy');
    expect(card.querySelector('[data-answer-chip]')!.textContent!.trim()).toBe('No');
    expect(Array.from(card.querySelectorAll('.cpk-list li')).map((l) => l.textContent!.trim())).toEqual(['Not written', 'Not displayed']);
    expect(diag.querySelector('[data-bullets="BaselineDiagnostic"]')!.textContent).toContain('No policy');
    const plan = el.querySelector('section[data-ms-panel="plan"]')!;
    const action = plan.querySelector('[data-bullets="HandholdingActionPlan"] li')!;
    expect(action.querySelector('.mp-ano')!.textContent!.trim()).toBe('1.1.1');
    expect(action.textContent).toContain('Write the policy');
    expect(Array.from(plan.querySelectorAll('[data-field="HActionPlanRemarks"] li')).map((l) => l.textContent!.trim())).toEqual(['First', 'Second']);
    // No action items in the diagnostic study, no gaps in the plan, one result per requirement.
    expect(diag.querySelector('[data-bullets="HandholdingActionPlan"]')).toBeNull();
    expect(plan.querySelector('[data-bullets="BaselineDiagnostic"]')).toBeNull();
    expect(el.querySelector('[data-trail-milestone="1"]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('M1 No');
  });

  it('shows the checkpoints the app answered at a progress review, with each actionable item Completed or Pending (2026-12-15)', async () => {
    const checkpoint = { id: 801, requirementId: 11, optionCode: '1', text: 'Policy', actions: ['Write the policy', 'Display it'], evidences: [],
      desktop: null, site: null, baseline: { value: 'No' as const, actions: ['Write the policy', 'Display it'], remarks: null },
      review1: 'Partial' as const, review2: null, review1Done: ['write the policy'], review2Done: [] };
    const options = [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Written quality policy' }];
    const base = details();
    await open(details({
      options, checkpoints: [checkpoint], checkpointStage: null, sections: [{ Id: 41, SectionCode: '1', SectionName: 'Leadership', NcCount: 2 }],
      requirements: [{ ...base.requirements[0], IsProposedActivityCompleted: 'Partial' }],
    }));
    await tab('Parameters');
    await expand('Leadership');
    const review = el.querySelector('section[data-ms-panel="review-2"]')!;
    const answered = review.querySelector('[data-review-checkpoint]')!;
    expect(answered.querySelector('b')!.textContent!.trim()).toBe('1.1.1');
    expect(answered.querySelector('.cpk-chip')!.textContent!.trim()).toBe('Partial');
    const items = Array.from(answered.querySelectorAll('.mp-rcp-item')).map((i) => i.textContent!.replace(/\s+/g, ' ').trim());
    expect(items).toEqual(['Completed Write the policy', 'Pending Display it']);
    // Not answered at review 2 yet: no checkpoint list there.
    expect(el.querySelector('section[data-ms-panel="review-3"] [data-review-checkpoints]')).toBeNull();
  });

  it("can't raise the ZED Consultant app's Partial or No to Yes (2026-12-04)", async () => {
    const base = { requirementId: 11, actions: ['Write the policy'], evidences: [], desktop: null, site: null, baseline: null, review1: null, review2: null };
    const checkpoints = [{ ...base, id: 801, optionCode: '1', text: 'Policy' }, { ...base, id: 802, optionCode: '2', text: 'Display' }];
    const options = [{ SectionCode: '1', RequirementCode: '1', OptionCode: '1', OptionName: 'Policy' }];
    await open(details({ options, checkpoints, checkpointStage: 'Baseline', appAnswers: { '801': 'Partial', '802': 'Yes' } }));
    await tab('Parameters');
    await expand('Leadership');
    const yes1 = el.querySelector<HTMLInputElement>('section[data-checkpoint="1"] input[value=Yes]')!;
    expect(yes1.disabled).toBe(true);
    expect(el.querySelector<HTMLInputElement>('section[data-checkpoint="1"] input[value=No]')!.disabled).toBe(false);
    expect(el.querySelector('section[data-checkpoint="1"] [data-app-locked]')!.textContent).toContain('Cannot be raised above the answer in the ZED Consultant app (Partial)');
    // The app's Yes leaves every answer open.
    expect(el.querySelector<HTMLInputElement>('section[data-checkpoint="2"] input[value=Yes]')!.disabled).toBe(false);
    expect(el.querySelector('section[data-checkpoint="2"] [data-app-locked]')).toBeNull();
  });

  it('adds and deletes bullets', async () => {
    await open(details());
    await tab('Parameters');
    await expand('Leadership');
    Array.from(el.querySelectorAll<HTMLInputElement>('input[type=button]')).filter((b) => b.value === 'Add More')[1].click();
    await settle();
    type('textarea', 'plan A');
    await settle();
    button('Update')!.click();
    await settle();
    const add = http.expectOne(API + '/bullets');
    expect(add.request.body).toEqual({ requirementId: 11, reqType: 'HandholdingActionPlan', text: 'plan A' });
    add.flush({ message: 'Added.' });
    await settle();
    http.expectOne(API).flush(details());
    await settle();

    button('Delete')!.click();
    await settle();
    // The confirmation pop-up (not confirm()).
    expect(el.querySelector('.modal h3')!.textContent).toContain('Delete this item?');
    (el.querySelector('.modal .cd-ok') as HTMLButtonElement).click();
    await settle();
    const del = http.expectOne(API + '/bullets/501');
    expect(del.request.method).toBe('DELETE');
    del.flush({ message: 'Deleted.' });
    await settle();
    http.expectOne(API).flush(details());
    await settle();
  });

  it('runs the completeness check before the consultant final submit', async () => {
    await open(details());
    await tab('Closing Meeting');
    button('Final Submit')!.click();
    await settle();
    http.expectOne(API + '/consultant/check').flush({ allowed: false, message: 'You may have missed one or more estimated time. Please review.' });
    await settle();
    expect(el.textContent).toContain('estimated time');
    expect(el.querySelector('#milestoneDialogTitle')).toBeNull();

    button('Final Submit')!.click();
    await settle();
    http.expectOne(API + '/consultant/check').flush({ allowed: true, message: '' });
    await settle();
    // 2026-11-17 (approved): the Admin's consultant final submit checklist.
    http.expectOne('/api/staff/submission-checklists/items/consultant-submit').flush({ title: 'Consultant final submit', items: [{ id: 'coi', text: 'No conflict of interest.' }] });
    await settle();
    expect((button('Submit') as HTMLInputElement).disabled).toBe(true);
    type('#milestoneDialogText', 'All done');
    await settle();
    expect((button('Submit') as HTMLInputElement).disabled).toBe(true);
    el.querySelector<HTMLInputElement>('[data-check="coi"]')!.click();
    await settle();
    button('Submit')!.click();
    await settle();
    const submit = http.expectOne(API + '/consultant/final-submit');
    expect(submit.request.body).toEqual({ remarks: 'All done', checklist: ['coi'] });
    submit.flush({ message: 'Milestone submitted to the Consultant Organisation.' });
    await settle();
    http.expectOne(API).flush(details({ status: 15, permissions: { ...details().permissions, canEdit: false, canConsultantFinalSubmit: false } }));
    await settle();
    expect(el.textContent).toContain('Milestone submitted');
  });

  it("lists everything missing, one per line, and names the co-consultants still to submit (2026-12-04)", async () => {
    await open(details({ pendingCoConsultants: ['Ravi Kumar (ZEDCC2000)'] }));
    await tab('Closing Meeting');
    expect(el.querySelector('[data-waiting-co]')!.textContent).toContain('Waiting for the web final submit of: Ravi Kumar (ZEDCC2000)');
    button('Final Submit')!.click();
    await settle();
    const message = 'Final submit is not possible yet. Please complete:\n• Closing meeting.\n• Web final submit of the co-consultant(s): Ravi Kumar (ZEDCC2000).';
    http.expectOne(API + '/consultant/check').flush({ allowed: false, message, missing: ['Closing meeting.', 'Web final submit of the co-consultant(s): Ravi Kumar (ZEDCC2000).'] });
    await settle();
    const alert = el.querySelector<HTMLElement>('.alert-danger')!;
    expect(alert.textContent).toContain('Closing meeting.');
    expect(alert.style.whiteSpace).toBe('pre-line');
    expect(el.querySelector('#milestoneDialogTitle')).toBeNull();
  });

  it('shows no waiting note once every co-consultant has submitted', async () => {
    await open(details({ pendingCoConsultants: [] }));
    await tab('Closing Meeting');
    expect(el.querySelector('[data-waiting-co]')).toBeNull();
  });

  it('shows the CO decisions the server allows, never a Reject (2026-12-07)', async () => {
    await open(details({ party: 'Co', status: 15, permissions: { ...details().permissions, canConsultantFinalSubmit: false, canCoFinalSubmit: true, canSendBack: true } }));
    await tab('Closing Meeting');
    expect(button('Send Back to Consultant')).toBeDefined();
    expect(button('Final Submit')).toBeDefined();
    expect(button('Reject')).toBeUndefined();
    button('Final Submit')!.click();
    await settle();
    // No item in the Admin's consultant organisation checklist: the fixed review box is asked.
    http.expectOne('/api/staff/submission-checklists/items/co-qc').flush({ title: 'Consultant organisation quality check', items: [] });
    await settle();
    expect((button('Submit') as HTMLInputElement).disabled).toBe(true);
    expect(el.querySelector('label[for="milestoneConfirm"] [data-key="staff.consultancy.milestone.review.checkbox"]')).not.toBeNull();
    el.querySelector<HTMLInputElement>('#milestoneConfirm')!.click();
    await settle();
    button('Submit')!.click();
    await settle();
    const co = http.expectOne(API + '/final-submit');
    expect(co.request.body).toEqual({ confirmed: true, checklist: [] });
    co.flush({ message: 'Milestone 1 completed.' });
    await settle();
    http.expectOne(API).flush(details({ status: 16 }));
    await settle();
  });

  it("asks the Admin's consultant organisation checklist in place of the review box (2026-11-17)", async () => {
    await open(details({ party: 'Co', status: 15, permissions: { ...details().permissions, canConsultantFinalSubmit: false, canCoFinalSubmit: true } }));
    await tab('Closing Meeting');
    button('Final Submit')!.click();
    await settle();
    http.expectOne('/api/staff/submission-checklists/items/co-qc').flush({
      title: 'Consultant organisation quality check', items: [{ id: 'quality', text: 'Quality checked.' }, { id: 'photos', text: 'Photos checked.' }],
    });
    await settle();
    expect(el.querySelector('#milestoneConfirm')).toBeNull();
    el.querySelector<HTMLInputElement>('[data-check="quality"]')!.click();
    await settle();
    expect((button('Submit') as HTMLInputElement).disabled).toBe(true);
    el.querySelector<HTMLInputElement>('[data-check="photos"]')!.click();
    await settle();
    expect((button('Submit') as HTMLInputElement).disabled).toBe(false);
    button('Submit')!.click();
    await settle();
    const co = http.expectOne(API + '/final-submit');
    expect(co.request.body).toEqual({ confirmed: true, checklist: ['quality', 'photos'] });
    co.flush({ message: 'Milestone 1 completed.' });
    await settle();
    http.expectOne(API).flush(details({ status: 16 }));
    await settle();
  });

  it("shows the CO's send-back remark to the consultants (2026-11-16)", async () => {
    await open(details({ status: 13, sentBack: { remarks: 'Add the HAP bullets', sentOn: '2026-11-16T10:00:00' } }));
    expect(el.querySelector('[data-sent-back]')!.textContent).toContain('Add the HAP bullets');
    expect(el.querySelector('[data-sent-back]')!.textContent).toContain('16 Nov 2026');
  });

  it('shows the CO the reasons and remark the unit rejected the milestone with (2026-12-16)', async () => {
    await open(details({ status: 15, applicantRejection: { reasons: 'Activities in the plan were not carried out; Other', remarks: 'The 5S training was not held', rejectedOn: '2026-12-16T09:30:00' } }));
    const box = el.querySelector('[data-applicant-rejection]')!.textContent!;
    expect(box).toContain('Rejected by the unit on 16 Dec 2026');
    expect(box).toContain('Activities in the plan were not carried out; Other');
    expect(box).toContain('The 5S training was not held');
  });

  it('shows no rejection box when the unit has not rejected the milestone', async () => {
    await open(details({ status: 15 }));
    expect(el.querySelector('[data-applicant-rejection]')).toBeNull();
  });

  it('lets the CO edit the consultant final comments in its review (status 15)', async () => {
    const closing = { id: 8, ncCount: 1, comments: 'Closed', photos: [], participants: [], editable: false };
    const co = details({
      party: 'Co', status: 15, closeMeetings: [closing],
      milestones: [{ NcCount: 1, CertificationStatus: 15, PUnitName: 'ACME', SaAssessorRemarks: 'Milestone done' }],
      permissions: { ...details().permissions, canConsultantFinalSubmit: false, canCoFinalSubmit: true, canSendBack: true, canEditFinalComments: true },
    });
    await open(co);
    await tab('Closing Meeting');
    expect(el.textContent).toContain('Consultant final comments');
    button('Edit Remarks')!.click();
    await settle();
    expect(el.querySelector<HTMLTextAreaElement>('#milestoneDialogText')!.value).toBe('Milestone done');
    expect(el.querySelector<HTMLTextAreaElement>('#milestoneDialogText')!.maxLength).toBe(2000);
    type('#milestoneDialogText', 'Milestone done and reviewed');
    await settle();
    button('Update')!.click();
    await settle();
    const req = http.expectOne(API + '/final-comments');
    expect(req.request.body).toEqual({ remarks: 'Milestone done and reviewed' });
    req.flush({ message: 'Remarks updated.' });
    await settle();
    http.expectOne(API).flush(co);
    await settle();
    expect(el.textContent).toContain('Remarks updated.');
  });

  it('shows no edit buttons to a viewer', async () => {
    const perms = {
      canEdit: false, editableFields: [], canEditBullets: false, canConsultantFinalSubmit: false, canCoFinalSubmit: false, canSendBack: false,
      canEditFinalComments: false,
    };
    await open(details({ party: 'Viewer', permissions: perms, requirements: [{ Id: 11, SectionCode: '1', RequirementCode: '1', Editable: false, Photos: [] }], bullets: [] }));
    await tab('Parameters');
    await expand('Leadership');
    expect(button('Edit')).toBeUndefined();
    expect(button('Add More')).toBeUndefined();
    await tab('Closing Meeting');
    expect(button('Final Submit')).toBeUndefined();
    expect(button('Edit Remarks')).toBeUndefined();
  });

  it('shows the overview per milestone and the locations', async () => {
    await open(details({
      milestones: [
        { NcCount: 1, ZedId: 'ZEDMSME000836', PUnitName: 'ACME', Certification: 'Silver', LastestCertification: 'Bronze', BdsFromDate: 'May 1, 2025', CoAssessorId: 'ZEDCC1019', CoAssessorName: 'Co One', SiteAssessorId: 'ZEDCC0015', SiteAssessorName: 'Lead' },
        { NcCount: 2, BdsFromDate: 'June 1, 2025', SiteAssessorId: 'ZEDCC0015', SiteAssessorName: 'Lead' },
      ],
      locations: [{ SaLatitude: '28.6', SaLongitude: '77.2' }],
      zedLocation: { ZedSaLatitude: '28.5', ZedSaLongitude: '77.1' },
    }));
    expect(el.textContent).toContain('Existing Level of Certification');
    // 2026-12-10: one visit range (no separate HAP dates) shows once.
    // 2026-12-14 (the user, approved design): one card per milestone with its details (no Handholding card, no Milestones section).
    const m1 = el.querySelector('[data-card="milestone-1"]')!;
    const m2 = el.querySelector('[data-card="milestone-2"]')!;
    expect(el.querySelector('[data-card="milestone-3"]')).toBeNull();
    expect(el.querySelector('.zc-ms-card')).toBeNull();
    expect(el.querySelector('[data-card="assessment"]')).toBeNull();
    expect(m1.textContent).toContain('Site visit dates');
    expect(m1.textContent).toContain('01 May 2025');
    expect(m1.textContent).toContain('Co-consultant (ID - name)');
    expect(m1.textContent).toContain('Co One');
    expect(m2.textContent).toContain('Progress Review 1');
    expect(m2.textContent).toContain('01 Jun 2025');
    expect(m2.textContent).not.toContain('Co-consultant');
    const loc = el.querySelector('[data-card="location"]')!;
    // 2026-12-16: a map per point, the unit's (certification) location first, the milestone's with its distance from it.
    expect([...loc.querySelectorAll('.zc-mapcell-title')].map((x) => x.textContent!.trim())).toEqual(['Certification location (unit)', 'Location-Milestone 1']);
    expect(loc.querySelectorAll('iframe.zc-map-frame').length).toBe(2);
    expect(loc.querySelectorAll('[data-from-unit]').length).toBe(1);
    expect(loc.querySelector('[data-from-unit]')!.textContent).toContain('km from the unit location');
    const maps = Array.from(loc.querySelectorAll<HTMLAnchorElement>('a[target=_blank]')).map((a) => a.getAttribute('href'));
    expect(maps).toEqual(['https://www.google.com/maps?q=28.5,77.1', 'https://www.google.com/maps?q=28.6,77.2']);
  });

  it('shows the approved overview: header card with the milestones as a centred status line and two summary cards (2026-12-02)', async () => {
    await open(details({
      milestone: 2,
      milestones: [
        { NcCount: 1, CertificationStatus: 16, ZedId: 'ZEDMSME000836', PUnitName: 'ACME', Certification: 'Silver', LastestCertification: 'Bronze', CertificationStatusDate: 'November 15, 2026', CertificationBodyUserId: 'ZEDCO0001', AgencyName: 'CO One', SiteAssessorId: 'ZEDCC0015', SiteAssessorName: 'Lead', PlantAddress: 'Plot 1, Guntur' },
        { NcCount: 2, SiteAssessorId: 'ZEDCC0016', SiteAssessorName: 'Lead Two' },
      ],
      zedLocation: { ZedSaLatitude: '28.5', ZedSaLongitude: '77.1' },
    }));
    const head = el.querySelector('zed-case-header')!;
    expect(head.querySelector('h2')!.textContent).toContain('ACME');
    // 2026-12-06 (approved design): the result chip by the title, then the others; the facts strip; the milestones in the Timeline.
    expect([...head.querySelectorAll('[data-chip]')].map((c) => c.textContent!.trim())).toEqual(['Handholding', 'Milestone 2 in progress']);
    // 2026-12-11 (the user): no facts strip and no status line in the header; the overview cards have them.
    expect(head.querySelector('.zc-facts')).toBeNull();
    expect(head.querySelector('.zc-status')).toBeNull();
    const steps = [...el.querySelectorAll('.zc-tl li')];
    expect(steps.map((s) => s.querySelector('.zc-tl-t')!.textContent!.trim())).toEqual(['Milestone 1', 'Milestone 2', 'Milestone 3']);
    expect(steps.map((s) => s.className.match(/zc-tl-(done|now|next)/)![1])).toEqual(['done', 'now', 'next']);
    expect(steps[0].querySelector('.zc-tl-w')!.textContent!.trim()).toMatch(/^15 Nov( 2026)?$/);
    // The tabs (Site tour included) stay; the unit facts strip and the old Unit card are gone.
    expect(el.querySelector('zed-unit-facts')).toBeNull();
    expect(el.textContent).toContain('Site Tour');
    expect(el.querySelectorAll('zed-case-summary table.zc-kv').length).toBe(3);
    const cell = (key: string) => Array.from(el.querySelector(`td[data-cell="${key}"]`)!.childNodes).filter((n) => n.nodeType !== Node.COMMENT_NODE)
      .map((n) => n.textContent!.replace(/\s+/g, ' ').trim()).filter(Boolean).join(' ');
    expect(cell('unit-name')).toBe('ACME');
    expect(cell('existing-level')).toBe('Bronze');
    expect(cell('m1-agency')).toBe('ZEDCO0001 CO One');
    expect(cell('m1-lead')).toBe('ZEDCC0015 Lead');
    expect(cell('m1-completed')).toBe('15 Nov 2026');
    expect(cell('m2-lead')).toBe('ZEDCC0016 Lead Two');
    expect(cell('m2-completed')).toBe('Not yet');
    expect(el.querySelector('[data-card="location"] a.zc-map-open')!.getAttribute('href')).toBe('https://www.google.com/maps?q=28.5,77.1');
  });

  it('keeps a milestone the lead consultant submitted as the current one until its consultant organisation completes it (2026-12-06)', async () => {
    await open(details({
      milestone: 1,
      milestones: [{ NcCount: 1, CertificationStatus: 15, CertificationStatusDate: 'December 1, 2026', ZedId: 'ZEDMSME000836', PUnitName: 'ACME', Certification: 'Silver', CertificationBodyUserId: 'ZEDCO0001', AgencyName: 'CO One', SiteAssessorId: 'ZEDCC0015' }],
    }));
    const head = el.querySelector('zed-case-header')!;
    void head;
    const steps = [...el.querySelectorAll('.zc-tl li')];
    expect(steps.map((s) => s.className.match(/zc-tl-(done|now|next)/)![1])).toEqual(['now', 'next', 'next']);
    expect(steps[0].querySelector('.zc-tl-w')!.textContent!.trim()).toBe('');
    const card = el.querySelector('[data-card="milestone-1"]')!;
    expect(card.textContent).toContain('Submitted, with the consultant organisation');
    expect(card.textContent).not.toContain('01 Dec 2026');
  });

  it("totals each consultant's hours and every consultant's together (2026-12-06)", async () => {
    const row = (id: string, ms: number, h: number, m: number) => ({ ConsultantId: id, MileStoneNo: ms, RowNumber: 1, TimeStamps: '02 Dec 2026', LoginTime: '09:00 AM', LogoutTime: '05:00 PM',
      NoOfHours: h, NoOfMinutes: m });
    await open(details({
      attendanceConsultants: [{ ConsultantId: 'ZEDCC1', AssessorName: 'Lead', AssessorType: 'Consultant' }, { ConsultantId: 'ZEDCC2', AssessorName: 'Co', AssessorType: 'CoConsultant' }],
      // A day without the punch-out (no duration) counts nothing.
      attendance: [row('ZEDCC1', 1, 6, 40), row('ZEDCC1', 2, 2, 30), row('ZEDCC2', 1, 0, 45), { ConsultantId: 'ZEDCC2', MileStoneNo: 2, RowNumber: 1, TimeStamps: '03 Dec 2026', LoginTime: '09:00 AM', NoOfMinutes: null }],
    }));
    await tab('Attendance');
    // 2026-12-14 (option B): a card per milestone with each consultant's hours; the latest milestone with attendance is open.
    const cards = [...el.querySelectorAll<HTMLButtonElement>('[data-attendance-milestone]')];
    expect(cards.map((c) => c.getAttribute('data-attendance-milestone'))).toEqual(['1', '2', '3']);
    expect(cards[0].textContent).toContain('7 h 25 m');
    expect(cards[0].textContent).toContain('Lead');
    expect(cards[2].textContent).toContain('Not started');
    expect(cards[1].getAttribute('aria-pressed')).toBe('true');
    // Milestone 2: one table per day, every consultant's pairs together; the open pair shows no time.
    expect([...el.querySelectorAll('[data-attendance-day] .abm-dh span:first-child')].map((x) => x.textContent!.trim())).toEqual(['Day 1 · 02 Dec 2026', 'Day 1 · 03 Dec 2026']);
    expect([...el.querySelectorAll('[data-attendance-pair-time]')].map((x) => x.textContent!.trim())).toEqual(['2 h 30 m', '-']);
    expect(el.querySelector('[data-punch="out"] .uv-chip')!.textContent).toBeDefined();
    cards[0].click();
    await settle();
    expect([...el.querySelectorAll('[data-attendance-pair-time]')].map((x) => x.textContent!.trim())).toEqual(['6 h 40 m', '45 m']);
    expect([...el.querySelectorAll('[data-attendance-day-total]')].map((x) => x.textContent!.trim())).toEqual(['7 h 25 m']);
    // "Consultant" is the lead, "CoConsultant" the co-consultant.
    expect([...el.querySelectorAll('[data-attendance-role]')].map((x) => x.textContent!.trim())).toContain('Lead consultant');
  });

  it('shows the basic information by section and milestone', async () => {
    await open(details({ basicInformation: [{ NcCount: 1, NumOfAccedents: '2', ElectriUnit: '500', TurnOver: '10 Cr' }] }));
    await tab('Basic Information');
    expect(el.textContent).toContain('Occupational (Workplace) Safety');
    expect(el.textContent).toContain('Financial Performance (Previous Financial Year)');
    // 2026-12-14: the sections in the left panel; one at a time on the right.
    const pick = async (title: string) => {
      [...el.querySelectorAll<HTMLButtonElement>('[data-bi-section]')].find((b) => b.textContent!.includes(title))!.click();
      await settle();
    };
    await pick('Energy Management');
    expect(el.textContent).toContain('Electrical');
    await pick('Occupational (Workplace) Safety');
    // 2026-12-01: one table per section, a column per milestone (no read-only input boxes).
    const value = (label: string) => el.querySelector<HTMLElement>(`td[aria-label="${label}"]`)?.textContent?.trim();
    expect(value('No. of accidents (incl. fatalities & disabilities caused, if any)')).toBe('2');
    expect(value('No. of near misses')).toBe('—');
    expect(Array.from(el.querySelectorAll('.info-table')[0].querySelectorAll('thead th')).map((h) => h.textContent!.trim())).toEqual(['Item', 'Milestone 1']);
  });

  it('2026-12-23: follows the form of the case: order, names, a section switched off, own fields and the savings in rupees', async () => {
    const own = (key: string, label: string, at1: string, at3: string, caseStudy: string | null = null) =>
      ({ key, label, type: 'number', milestone: caseStudy ? 3 : null, caseStudy, better: null, figure: null, at1, at3 });
    await open(details({
      basicInformation: [{ NcCount: 1, TurnOver: '100', NumOfDeliveries: '5' }, { NcCount: 3, TurnOver: '120', NumOfDeliveries: '6' }],
      basicForm: [
        { key: 'financialPerformance', custom: false, on: true, milestone: null, renamed: 'Money matters', fields: [own('cf_orders', 'Orders', '4', '9')] },
        { key: 'occupationalSafety', custom: false, on: false, milestone: null, renamed: null, fields: [] },
        { key: 'measurementOfTimelyDelivery', custom: false, on: true, milestone: null, renamed: null, fields: [] },
        { key: 'sec_savings', custom: true, on: true, milestone: 3, renamed: 'Savings', fields: [own('cf_energy', 'Savings from energy', '', '420000', 'saving'), own('cf_ot', 'Savings from overtime', '', '180000', 'saving')] },
      ],
    } as never));
    [...el.querySelectorAll<HTMLButtonElement>('.nav-tabs button, [role=tab]')].find((b) => b.textContent!.includes('Basic Information'))?.click();
    await settle();
    const chips = [...el.querySelectorAll<HTMLButtonElement>('[data-bi-section]')];
    expect(chips.map((c) => c.getAttribute('data-bi-section'))).toEqual(['photos', '8', '1', 'sec_savings']);
    expect(chips[1].textContent).toContain('Money matters');
    chips[1].click();
    await settle();
    expect(el.textContent).toContain('Orders');
    chips[3].click();
    await settle();
    expect(el.textContent).toContain('₹4,20,000');
    expect([...el.querySelectorAll('[data-bi-savings]')].map((c) => c.textContent!.trim())).toContain('₹6,00,000');
  });

  it('compares the basic information and site photos of every captured milestone (2026-12-14)', async () => {
    const photo = (name: string, ncCount: number) => ({ id: ncCount, name, url: FILES + `x/${name}-${ncCount}.jpg`, createdDate: 'December 1, 2026', ncCount, assessorId: null });
    await open(details({
      basicInformation: [
        { NcCount: 3, NumOfAccedents: '3', NumOfDeliveriesOntimeFull: '10', ManHoursLast: '9', NumOfDeliveries: '6', LosttimeInjuryfreqRate: '7' },
        { NcCount: 1, NumOfAccedents: '9', NumOfDeliveriesOntimeFull: '7', ManHoursLast: '7', NumOfDeliveries: '4', LosttimeInjuryfreqRate: '7' },
      ],
      siteExterior: [photo('Site Exterior Photo', 1), photo('Site Interior Photo', 1), { ...photo('Site Exterior Photo', 2), notConfirmed: true }, photo('Site Exterior Photo', 3)],
    }));
    await tab('Basic Information');
    // Site photos open first, as Compare (photo x milestone, milestone 2 included).
    const grid = el.querySelector('[data-bi-photos] table')!;
    expect(Array.from(grid.querySelectorAll('thead th')).map((h) => h.textContent!.trim())).toEqual(['Photo', 'Milestone 1', 'Milestone 2', 'Milestone 3']);
    // 2026-12-30: the outside picture of milestone 2 was let through without being confirmed as real.
    expect(Array.from(grid.querySelectorAll('[data-photo-unconfirmed]')).map((c) => c.closest('td')!.getAttribute('data-label'))).toEqual(['Milestone 2']);
    const interior = grid.querySelectorAll('tbody tr')[1];
    expect(interior.querySelectorAll('img').length).toBe(1);
    expect(interior.textContent).toContain('Not captured');
    // On a phone the head row is hidden: each cell names its milestone.
    expect(Array.from(interior.querySelectorAll('td')).map((c) => c.getAttribute('data-label'))).toEqual(['Milestone 1', 'Milestone 2', 'Milestone 3']);
    el.querySelector<HTMLButtonElement>('[data-bi-view="2"]')!.click();
    await settle();
    expect(el.querySelectorAll('[data-bi-photo-tiles] img').length).toBe(1);
    // The left panel counts what improved / got worse per section.
    const safety = el.querySelector<HTMLButtonElement>('[data-bi-section="0"]')!;
    expect(safety.querySelector('.uv-chip.good')!.textContent).toContain('1');
    expect(safety.querySelector('.uv-chip.bad')!.textContent).toContain('1');
    safety.click();
    await settle();
    expect(el.querySelector<HTMLButtonElement>('[data-bi-view="2"]')!.disabled).toBe(true);
    expect(Array.from(el.querySelectorAll('.info-table')[0].querySelectorAll('thead th')).map((h) => h.textContent!.trim())).toEqual(['Item', 'Milestone 1', 'Milestone 3', 'Change']);
    const change = (field: string) => el.querySelector(`[data-bi-change="${field}"] .bi-ch`);
    expect(change('NumOfAccedents')!.textContent!.trim()).toBe('▼ 6 (−66.67%)');
    expect(change('NumOfAccedents')!.className).toContain('good');
    expect(change('ManHoursLast')!.className).toContain('bad');
    expect(change('LosttimeInjuryfreqRate')!.textContent!.trim()).toBe('No change');
    el.querySelector<HTMLButtonElement>('[data-bi-section="1"]')!.click();
    await settle();
    expect(change('NumOfDeliveriesOntimeFull')!.className).toContain('good');
    expect(change('NumOfDeliveries')!.className).toContain('plain');
    el.querySelector<HTMLButtonElement>('[data-bi-view="1"]')!.click();
    await settle();
    expect(Array.from(el.querySelectorAll('.info-table')[0].querySelectorAll('thead th')).map((h) => h.textContent!.trim())).toEqual(['Item', 'Milestone 1']);
  });

  it("plays milestone 3's owner video and shows the owner's photograph, name and designation", async () => {
    const video = FILES + 'consultancymobileapi/SaPhotos/ZEDMSME000836/Silver/OwnerVideo/OV-1.mp4';
    const photo = FILES + 'consultancymobileapi/SaPhotos/ZEDMSME000836/Silver/OwnerPhoto/OP-1.jpg';
    await open(details({
      ownerVideo: {
        videoUrl: video, durationSeconds: 58, recordedAt: 'Dec 01, 2026 10:15 AM', latitude: '28.61', longitude: '77.20',
        photoUrl: photo, name: 'R. Sharma', designation: 'Proprietor',
      },
    }));
    await tab('Owner video bytes');
    const card = el.querySelector('[data-owner-video]')!;
    const player = card.querySelector<HTMLVideoElement>('video')!;
    expect(player.getAttribute('src')).toBe(video);
    expect(player.hasAttribute('controls')).toBe(true);
    expect(card.querySelector('img')!.getAttribute('src')).toBe(photo);
    expect(card.querySelector('[data-owner-name]')!.textContent!.trim()).toBe('R. Sharma');
    expect(card.querySelector('[data-owner-designation]')!.textContent!.trim()).toBe('Proprietor');
    expect(card.textContent).toContain('Milestone 3');
    expect(card.textContent).toContain('View photograph');
    expect(card.textContent).toContain('01 Dec 2026, 10:15 AM');
    expect(card.querySelector('[data-owner-length]')!.textContent!.trim()).toBe('58 s');
    expect(card.textContent).toContain('28.61000, 77.20000');
  });

  it('shows the owner video empty state while nothing has been sent', async () => {
    await open(details({ ownerVideo: null }));
    await tab('Owner video bytes');
    expect(el.querySelector('[data-owner-video]')).toBeNull();
    expect(el.querySelector('.tab-pane video')).toBeNull();
    const empty = el.querySelector('[data-owner-video-empty]')!;
    expect(empty.querySelector('.ms-empty')!.textContent).toContain('No owner video yet.');
    // Where the unit is: milestone 1 in progress, milestone 3 brings the owner video.
    expect(empty.querySelector('[data-owner-step="1"]')!.classList).toContain('now');
    expect(empty.querySelector('[data-owner-step="3"]')!.textContent).toContain('owner video');
  });

  it('lays the tabs out as an even bar and keeps Observations out of it', async () => {
    await open(details());
    const bar = el.querySelector('.ms-tabs')!;
    expect(bar.classList).toContain('uv-tabs');
    // 2026-12-06: "Consultants Selfie" only with selfies of the old app (none here).
    expect(bar.querySelectorAll('.nav-link').length).toBe(10);
    expect(Array.from(bar.querySelectorAll('.nav-link')).map((b) => b.textContent!.trim())).not.toContain('Consultants Selfie');
    // 2026-12-01: the owner video bytes come just before the closing meeting.
    expect(Array.from(bar.querySelectorAll('.nav-link')).slice(-2).map((b) => b.textContent!.trim())).toEqual(['Owner video bytes', 'Closing Meeting']);
    expect(bar.querySelector('zed-qo-button')).toBeNull();
    expect(el.querySelector('.tab-content')!.classList).toContain('uv-main');
  });

  it('shows Consultants Selfie for a case with selfies of the old app', async () => {
    await open(details({ selfies: [{ id: 9, name: 'Selfie', url: FILES + 'consultancymobileapi/SaPhotos/ZEDMSME000836/Silver/Selfie/9.jpg', createdDate: null, ncCount: 1, assessorId: null }] }));
    const bar = el.querySelector('.ms-tabs')!;
    expect(bar.querySelectorAll('.nav-link').length).toBe(11);
    expect(Array.from(bar.querySelectorAll('.nav-link')).map((b) => b.textContent!.trim())).toContain('Consultants Selfie');
  });

  it('shows the consultancy plan one milestone at a time, as the assessment plan (2026-12-14)', async () => {
    await open(details({
      milestone: 1,
      sections: [{ SectionCode: '1', SectionName: 'Quality', SectionsOrder: '1' }, { SectionCode: '2', SectionName: 'Safety', SectionsOrder: '2' }],
      allotments: [
        { SectionCode: '1', NcCount: 2, AllotedAssessorId: 'ZEDCC1', AllotedAssessorName: 'Lead', AssessorRank: 'Lead Consultant' },
        { SectionCode: '1', NcCount: 1, AllotedAssessorId: 'ZEDCC2', AllotedAssessorName: 'Co', AssessorRank: 'Co consultant' },
      ],
    }));
    await tab('Consultancy Plan');
    const table = () => el.querySelector('[data-plan]')!;
    expect(Array.from(table().querySelectorAll('thead th')).map((h) => h.textContent!.trim())).toEqual(['#', 'Parameter', 'Consultant', 'Role']);
    const row = (i: number) => table().querySelectorAll('tbody tr')[i];
    expect(row(0).textContent).toContain('ZEDCC2');
    expect(Array.from(row(0).querySelectorAll('td[data-label]')).map((c) => c.getAttribute('data-label'))).toEqual(['Consultant', 'Role']);
    expect(row(0).querySelector('[data-plan-role]')!.textContent!.trim()).toBe('Co-consultant');
    expect(row(1).querySelector('[data-not-allocated]')).not.toBeNull();
    expect(el.querySelector('[data-plan-counts]')!.textContent).toContain('2 parameters · Co 1');
    el.querySelector<HTMLButtonElement>('[data-plan-milestone="2"]')!.click();
    await settle();
    expect(row(0).querySelector('[data-plan-role]')!.textContent!.trim()).toBe('Lead consultant');
    expect(row(0).textContent).toContain('ZEDCC1');
  });

  it('edits the remarks of a meeting the server marks editable', async () => {
    const meeting = { id: 7, ncCount: 1, comments: 'Opening held', photos: [], participants: [{ Name: 'Owner', Designation: 'MD' }], editable: true };
    await open(details({ openMeetings: [meeting], closeMeetings: [{ ...meeting, id: 8, editable: false }] }));
    await tab('Closing Meeting');
    expect(button('Edit Remarks')).toBeUndefined();
    await tab('Opening Meeting');
    expect(el.querySelector('[data-participants] tbody')!.textContent).toContain('Owner');
    // 2026-12-16: no Held / date / count line; the participants under a "Participants (N)" heading.
    expect(el.querySelector('[data-meeting="open"] [data-held], [data-meeting="open"] .zm-bar')).toBeNull();
    expect(el.querySelector('[data-meeting="open"] .zm-people .zm-box-h')!.textContent).toContain('Participants (1)');
    button('Edit Remarks')!.click();
    await settle();
    expect(el.querySelector<HTMLTextAreaElement>('#milestoneDialogText')!.value).toBe('Opening held');
    type('#milestoneDialogText', 'Opening held with the owner');
    await settle();
    button('Update')!.click();
    await settle();
    const req = http.expectOne(API + '/meetings/7/remarks');
    expect(req.request.body).toEqual({ remarks: 'Opening held with the owner' });
    req.flush({ message: 'Remarks updated.' });
    await settle();
    http.expectOne(API).flush(details());
    await settle();
    expect(el.textContent).toContain('Remarks updated.');
  });

  it('tells a co-consultant the meetings are on the lead consultant\'s page, not "Not held yet" (2026-12-17)', async () => {
    await open(details({ party: 'CoConsultant', openMeetings: [], closeMeetings: [] }));
    await tab('Closing Meeting');
    expect(el.querySelector('[data-meeting-empty]')).toBeNull();
    expect(el.querySelector('[data-meeting-lead]')!.textContent).toContain('The lead consultant holds the closing meeting');
    await tab('Opening Meeting');
    expect(el.querySelector('[data-meeting-lead]')!.textContent).toContain('The lead consultant holds the opening meeting');
  });
});

// 2026-12-04 (the user): what was confirmed Yes before is not asked at the later progress reviews.
describe('carriedCheckpoint', () => {
  const point = (baseline: 'Yes' | 'Partial' | 'No' | null, review1: 'Yes' | 'Partial' | 'No' | null = null) =>
    ({ id: 1, requirementId: 1, optionCode: '1', text: 'x', actions: [], evidences: [], desktop: null, site: null,
      baseline: baseline ? { value: baseline, actions: [], remarks: null } : null, review1, review2: null }) as never;
  it('hides a baseline Yes at review 1, and a baseline or review 1 Yes at review 2', () => {
    expect(carriedCheckpoint(point('Yes'), 'Review1')).toBe(true);
    expect(carriedCheckpoint(point('No', 'Yes'), 'Review1')).toBe(false);
    expect(carriedCheckpoint(point('No', 'Yes'), 'Review2')).toBe(true);
    expect(carriedCheckpoint(point('Yes'), 'Review2')).toBe(true);
    expect(carriedCheckpoint(point('Partial', 'No'), 'Review2')).toBe(false);
    expect(carriedCheckpoint(point('Yes'), 'Baseline')).toBe(false);
    expect(carriedCheckpoint(point('Yes'), null)).toBe(false);
  });
});

// 2026-12-14 (the user): the progress reviews answer only "Is proposed activity completed", per requirement.
describe('carriedRequirement', () => {
  const point = (baseline: 'Yes' | 'Partial' | 'No' | null, review1: 'Yes' | 'Partial' | 'No' | null = null) =>
    ({ id: 1, requirementId: 1, optionCode: '1', text: 'x', actions: [], evidences: [], desktop: null, site: null,
      baseline: baseline ? { value: baseline, actions: [], remarks: null } : null, review1, review2: null }) as never;
  it('drops a requirement all Yes at the baseline, and one completed (Yes) at review 1 from review 2', () => {
    expect(carriedRequirement([point('Yes'), point('Yes')], 'Review1', null)).toBe(true);
    expect(carriedRequirement([point('Yes'), point('No')], 'Review1', null)).toBe(false);
    expect(carriedRequirement([], 'Review1', 'Yes')).toBe(false);
    expect(carriedRequirement([point('No')], 'Review2', ' yes ')).toBe(true);
    expect(carriedRequirement([point('No')], 'Review2', 'Partial')).toBe(false);
    expect(carriedRequirement([point('Yes')], 'Review2', null)).toBe(true);
  });
});
