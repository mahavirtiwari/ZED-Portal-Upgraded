import { formatDate } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { setPageTexts } from '../../content/page-text';
import { BenefitPayment, Benefits } from '../benefits/benefits.api';
import { DashboardPage } from './dashboard';

const schemeTile = (code: string, state = 'open', more: object = {}) => ({
  code, title: `Scheme ${code}`, highlight: 'Up to Rs. 1,00,000', details: 'For certified units', icon: 'star', state, note: null, message: null,
  applicationId: null, status: null, level: 'Bronze', grade: { sharePercent: 50, maxAmount: 100000 }, activationMode: 'Levels', activationLevels: ['Bronze', 'Silver'],
  ...more,
});

/** 2026-11-20: the Financial Assistance card's scheme (FA), open. */
const FA_OPEN = { scheme: schemeTile('FA', 'open'), legacy: false };

/** GET api/msme/incentive-schemes without Admin schemes (the TU card keeps its own rule; the FA card opens its scheme). */
const NO_SCHEMES = { schemes: [], tu: { direct: false, scheme: null, legacy: false }, fa: FA_OPEN };

const paid = (key: string, code: string, scheme: string, level: string | null, amount: number | null, more: Partial<BenefitPayment> = {}): BenefitPayment =>
  ({ key, code, scheme, level, category: 'Quality', paidOn: '2025-03-04', reference: `UTR-${key}`, amount, approved: null, ...more });

describe('DashboardPage', () => {
  let fixture: ComponentFixture<DashboardPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  /** GET api/msme/benefits. */
  let benefits: Benefits = { payments: [], running: [], rewards: [] };
  afterEach(() => { benefits = { payments: [], running: [], rewards: [] }; });
  /** The levels the server charges in full, without subsidy (level-fee-details' fullFee). */
  let fullFee: string[] = [];
  beforeEach(() => { fullFee = []; });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(certStatus: Record<string, unknown>, msme: Record<string, unknown> = {}, reCertification = 0,
                        incentives: object = { builtIn: [], incentives: [] }, levels: object[] = [], basic: Record<string, unknown> = {},
                        levelFees: Record<string, number | null> = {}, certifiedOn?: Record<string, string>, schemes: object = NO_SCHEMES, extra: object = {}) {
    fixture = TestBed.createComponent(DashboardPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://old.example' });
    http.expectOne('/api/msme/dashboard').flush({
      msme: { ZedId: 'ZEDMSME000001', EnterpriseName: 'Acme Castings', EnterpriseType: 'Micro', ...msme },
      basicInfo: { UdyogAadharNo: 'UDYAM-UP-29-0003915', ReCertification: reCertification, ...basic },
      certStatus: { BronzeStatus: 0, SilverStatus: 0, GoldStatus: 0, ...certStatus },
      ...(certifiedOn ? { certifiedOn } : {}),
      ...extra,
    });
    for (const r of http.match('/api/msme/dashboard/incentives')) r.flush(incentives);
    for (const r of http.match('/api/public/levels')) r.flush(levels);
    for (const r of http.match('/api/msme/dashboard/level-fee-details')) r.flush({ fees: levelFees, fullFee });
    for (const r of http.match('/api/msme/incentive-schemes')) r.flush(schemes);
    for (const r of http.match('/api/msme/benefits')) r.flush(benefits);
    await settle();
  }

  const card = (level: string) => el.querySelector(`.panel-${level}`) as HTMLElement;
  const keys = () => [...el.querySelectorAll('zed-text')].map((t) => t.getAttribute('data-key'));
  const consent = () => (el.querySelector('input[name="consent"]') as HTMLInputElement).click();
  const button = (label: string) => [...el.querySelectorAll('button, a')].find((b) => b.textContent!.trim().startsWith(label)) as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DashboardPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    window.scrollTo = () => undefined;
  });

  afterEach(() => {
    // 2026-12-16 (the user: "remove the bottom feedback section"): no feedback request; any would fail verify().
    // 2026-12-18: the texts' values (parameters, fee, reward) are asked once; none are needed by these checks.
    http?.match((r) => r.url.endsWith('/text-values')).forEach((r) => r.flush({ common: {}, levels: {} }));
    http.verify();
  });

  it('shows the unit, Bronze as the recommended next level and the others not started for a new MSME', async () => {
    await render({});
    expect(el.textContent).toContain('Acme Castings');
    expect(el.textContent).toContain('ZEDMSME000001'); // 2026-12-16: the ZED ID beside the name (no Udyam tag)
    for (const level of ['bronze', 'silver', 'gold']) expect(card(level).classList).not.toContain('plant-activity-disabled');
    // The next level is ready to apply; 2026-11-18 (the user): no "Recommended next" tag or outline.
    expect(card('bronze').textContent).toContain('Ready to apply');
    expect(card('bronze').classList).not.toContain('is-rec');
    expect(card('bronze').textContent).not.toContain('RECOMMENDED NEXT');
    for (const level of ['silver', 'gold']) {
      expect(card(level).textContent).toContain('Not started');
      expect(card(level).classList).not.toContain('is-rec');
    }
    // Bronze has three steps, Silver and Gold four.
    expect(card('bronze').querySelectorAll('.stepper li').length).toBe(3);
    for (const level of ['silver', 'gold']) expect(card(level).querySelectorAll('.stepper li').length).toBe(4);
    // The unit is in the band at the top; the side bar is gone.
    expect(el.querySelector('zed-msme-unit-summary')).toBeNull();
    // The breadcrumb, "Welcome, <unit>", when it was refreshed and Refresh; no level in progress before a payment.
    expect(el.querySelector('zed-page-head .ph-crumb')!.textContent).toContain('Dashboard');
    expect(el.querySelector('zed-page-head .ph-title')!.textContent).toBe('Welcome, Acme Castings');
    expect(el.querySelector('zed-page-head .ph-sub')!.textContent).toMatch(/^Last refreshed on \d{1,2} \w{3} \d{4}, \d{2}:\d{2} (AM|PM)$/);
    expect(el.querySelector('zed-page-head .refresh-btn')).toBeTruthy();
    expect(el.querySelector('.next-step')).toBeNull();
    // Your next steps: apply for the recommended level (to the disclaimer); no current level before a certification.
    const steps = [...el.querySelectorAll('.ns-card')];
    expect(steps.map((c) => c.querySelector('h3')!.textContent)).toEqual(['Apply for Bronze certification']);
    expect(el.querySelector('.uc-facts')).toBeNull();
    // 2026-11-15: no separate green app banner; the foot has Contact ZED and the app's store links (Admin → Links).
    expect(el.querySelector('.app-banner')).toBeNull();
    expect(el.querySelector('zed-dash-extras a[href="https://play.google.com/store/apps/details?id=com.qci.zed.msme"]')!.textContent).toContain('Android app');
    expect(el.querySelector('zed-dash-extras a[href="https://apps.apple.com/in/app/zed-msme/id1631537071"]')!.textContent).toContain('iOS app');
    expect(el.querySelector('zed-dash-extras a[href="https://zed.msme.gov.in/contact-us"]')!.textContent).toContain('Contact ZED');
    // 2026-11-18 (the user's applicant designs): the scheme guidelines (Admin → Links) and the app's QR code.
    expect(el.querySelector('zed-dash-extras a[href="https://zed.msme.gov.in/uploads/Guideline_Book.pdf"]')!.textContent).toContain('Scheme guidelines');
    expect(el.querySelector('zed-dash-extras')!.textContent).toContain('Talk to the ZED helpdesk or read the scheme guidelines.');
    expect(el.querySelector('zed-dash-extras img[src="/Images/qrcode.png"]')).toBeTruthy();
    (steps[0].querySelector('button') as HTMLButtonElement).click();
    await settle();
    expect(el.textContent).toContain('Disclaimer / declaration');
  });

  it('names the unit by the plant chosen at registration, not the enterprise (2026-12-12)', async () => {
    await render({}, { PUnitName: 'Acme Unit 2' });
    expect(el.querySelector('zed-page-head .ph-title')!.textContent).toBe('Welcome, Acme Unit 2');
    expect(el.querySelector('.unit-card h3')!.textContent).toBe('Acme Unit 2');
  });

  it('shows the next step of the first paid level that is not completed', async () => {
    await render({ BronzeStatus: 1 }, { IsBronzePaymentDone: 1 });
    const next = el.querySelector('.next-step') as HTMLElement;
    expect(next.textContent).toContain('Continue Bronze certification');
    expect(next.textContent).toContain('Complete Basic Information & Documents in the ZED MSME app and final submit.');
    expect(next.querySelector('a')!.getAttribute('href')).toBe('/msme/certification/Bronze');
  });

  it('asks for the non-conformances in the next step', async () => {
    await render({ BronzeStatus: 4 }, { IsBronzePaymentDone: 1 });
    const next = el.querySelector('.next-step') as HTMLElement;
    expect(next.classList).toContain('is-nc');
    expect(next.textContent).toContain('in the ZED MSME app');
  });

  it('marks the open NC round on the current step of the level stepper (2026-12-17, certification e2e)', async () => {
    await render({ BronzeStatus: 4 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], {}, {}, undefined, NO_SCHEMES, { openNc: { Bronze: 1 } });
    const marks = [...card('bronze').querySelectorAll('[data-nc]')];
    expect(marks.map((m) => m.textContent!.trim())).toEqual(['NC 1 open']);
    // Under the current step's label (the labels row follows the dots).
    expect(marks[0].parentElement!.classList).toContain('on');
    expect(card('bronze').querySelector('.stepper')!.getAttribute('aria-label')).toContain('NC 1 open');
  });

  it('tells the unit its application is partially rejected and when the agency reviews it (2026-12-17, certification e2e)', async () => {
    await render({ BronzeStatus: 17 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], {}, {}, undefined, NO_SCHEMES, { partialRejection: { Bronze: '2027-01-01' } });
    const next = el.querySelector('.next-step') as HTMLElement;
    expect(next.classList).toContain('is-nc');
    expect(next.textContent).toContain('Bronze application partially rejected');
    expect(next.textContent).toContain('Your application is partially rejected; the agency reviews it by 1 Jan 2027.');
  });

  it('tells the unit its last application was rejected, with its report, until it applies again (2026-12-17, certification e2e)', async () => {
    await render({}, {}, 0, undefined, [], {}, {}, undefined, NO_SCHEMES, { lastRejected: { Bronze: { record: 'ZEDMSME000001_D_48', on: '2026-12-17' } } });
    const line = card('bronze').querySelector('[data-rejected]')!;
    expect(line.textContent).toContain('Your last Bronze application was rejected on 17 Dec 2026.');
    expect(line.querySelector('a')!.getAttribute('href')).toBe('/msme/report/assessment/Bronze?record=ZEDMSME000001_D_48');
    expect(card('silver').querySelector('[data-rejected]')).toBeNull();
  });

  it('says "full fee (no subsidy)" for a level the server charges in full: a rejected unit applying again (2026-12-17)', async () => {
    const level = (code: string) => ({ code, name: code, description: null, comment: null, logoUrl: null, assessmentMode: 'Site', validityMonths: 36, fee: null });
    fullFee = ['Silver'];
    await render({ BronzeStatus: 16 }, { IsBronzePaymentDone: 1 }, 0, undefined, [level('Bronze'), level('Silver'), level('Gold')], {}, { Silver: 47200, Gold: 18880 });
    const note = (code: string) => card(code).querySelector('.lv-facts > div:last-child dd small')!.textContent;
    expect(note('silver')).toBe('incl. GST, full fee (no subsidy)');
    expect(note('gold')).toBe('incl. GST, after subsidy');
  });

  it('shows the unit band, and on each card its validity, surveillance and fee and how far the bar is filled', async () => {
    const level = (code: string, name: string, more: object = {}) => ({ code, name, description: null, comment: null, logoUrl: null,
      assessmentMode: 'Site', validityMonths: 36, fee: null, surveillance: { firstDueMonths: 12, count: null, intervalMonths: null }, ...more });
    await render({ BronzeStatus: 3 }, { IsBronzePaymentDone: 1, PledgeOn: 'October 28, 2026' }, 0, undefined, [
      level('Bronze', 'Bronze', { assessmentMode: 'Desktop', surveillance: { firstDueMonths: 15, count: null, intervalMonths: null } }),
      level('Silver', 'Silver'), level('Gold', 'Gold'),
      level('ZEDX', 'ZED-X (Export)', { validityMonths: 60, fee: 75000, surveillance: { firstDueMonths: 15, count: 2, intervalMonths: 12 } }),
    ], {}, { ZEDX: 75000 });
    const band = el.querySelector('.unit-card') as HTMLElement;
    expect(band.querySelector('h3')!.textContent).toBe('Acme Castings');
    expect([...band.querySelectorAll('.id-tag')].map((t) => [t.querySelector('i')!.textContent, t.lastChild!.textContent]))
      .toEqual([['ZED ID', 'ZEDMSME000001']]); // 2026-12-16: no Udyam / plant tags; the ZED ID beside the name.
    expect(band.querySelector('.uc-title .id-tag')).toBeTruthy();
    expect(band.textContent).not.toContain('UDYAM-UP-29-0003915');
    expect(band.querySelector('.ent')!.classList).toContain('ent-micro');
    expect(band.querySelector('.pledge')!.textContent).toContain('ZED Pledge taken on October 28, 2026');
    expect(band.querySelector('a[href="/msme/pledge-certificate"]')).toBeTruthy();

    const facts = (code: string) => [...card(code).querySelectorAll('.lv-facts > div')].map((d) => `${d.querySelector('dt')!.textContent}: ${d.querySelector('dd b')!.textContent}`);
    // Bronze is paid (2026-11-20: a paid level says so instead of a fee).
    expect(facts('bronze')).toEqual(['Valid for: 3 years', 'Surveillance: 1 visit (month 15)', 'Your fee: Paid']);
    expect(facts('silver')).toEqual(['Valid for: 3 years', 'Surveillance: 1 visit (month 12)']);
    expect(facts('zedx')).toEqual(['Valid for: 5 years', 'Surveillance: 2 visits (month 15, 27)', 'Your fee: ₹ 75,000']);
    expect(card('zedx').querySelector('.lv-facts > div:last-child dd small')!.textContent).toBe('incl. GST, after subsidy');

    // Bronze at status 3: the first step done, the second in hand, so the bar is half filled.
    const bar = (code: string) => (card(code).querySelector('.lv-steps') as HTMLElement).style.getPropertyValue('--fill');
    expect(bar('bronze')).toBe('0.5');
    expect(bar('silver')).toBe('0');
    // An applied level: VIEW DETAILS and the arrow, both to its details; a level not applied for: VIEW DETAILS and APPLY.
    expect([...card('bronze').querySelectorAll('.lv-actions a')].map((a) => a.getAttribute('href'))).toEqual(['/msme/certification/Bronze', '/msme/certification/Bronze']);
    expect([...card('silver').querySelectorAll('.lv-actions button')].map((b) => b.textContent!.trim())).toEqual(['View details', 'Apply']);
  });

  it('greys out Silver and Gold while Bronze is in progress, and marks Bronze steps', async () => {
    await render({ BronzeStatus: 3 }, { IsBronzePaymentDone: 1 });
    expect(card('bronze').textContent).toContain('In progress');
    // 2026-11-18: the level in progress is the recommended next one.
    expect(card('bronze').classList).not.toContain('is-rec');
    expect(card('silver').classList).toContain('plant-activity-disabled');
    expect(card('gold').classList).toContain('plant-activity-disabled');
    // A locked level says so, and why.
    expect(card('silver').querySelector('.lv-status')!.textContent!.trim()).toBe('Locked');
    expect(card('silver').querySelector('.lv-lock-note')).toBeTruthy();
    expect(el.querySelector('.next-step')!.textContent).toContain('under assessment');

    const steps = [...card('bronze').querySelectorAll('.stepper li')].map((li) =>
      ['completed', 'current'].find((c) => li.classList.contains(c)) ?? '',
    );
    expect(steps).toEqual(['completed', 'current', '']);
    // Paid levels link to the certification details page instead of APPLY.
    expect(card('bronze').querySelector('a[href="/msme/certification/Bronze"]')).toBeTruthy();
  });

  it('shows the built-in incentive cards as the Admin set them and the incentives put on the dashboard', async () => {
    const titles = () => [...el.querySelectorAll('.inc-card h4')].map((h) => h.textContent!.trim());
    await render({ BronzeStatus: 6 }, {}, 0, {
      builtIn: [
        { card: 'JOINING_REWARD', title: 'Welcome Reward', highlight: 'Rs. 12,000/-', details: 'For new units', active: true },
      ],
      incentives: [
        { id: 57, title: 'Export Booster', highlight: 'Up to Rs. 5,00,000/-', details: 'Line one. Line two.', department: 'MoMSME', contactPerson: 'Officer',
          email: 'o@msme.gov.in', mobileNo: '011', webLink: 'https://scheme.example.org', videoLink: null,
          applicableForBronze: false, applicableForSilver: true, applicableForGold: false },
      ],
    });
    // Joining Reward with the Admin's wording; the others as before V4; the incentive before the stakeholder cards.
    expect(titles()).toEqual(['Welcome Reward', 'Financial Assistance', 'Handholding Support', 'Technology Upgradation', 'Export Booster',
      'Ministry of MSME', 'States/UTs', 'Financial Institutions', 'Other Incentives']);
    expect(el.textContent).toContain('Rs. 12,000/-');
    // Bronze certified only: a Silver incentive is locked, says why, and its details open from View details.
    const exportCard = [...el.querySelectorAll('.inc-card')].find((p) => p.textContent!.includes('Export Booster')) as HTMLElement;
    expect(exportCard.classList).toContain('is-locked');
    expect(exportCard.querySelector('.inc-chip')!.textContent!.trim()).toBe('Locked');
    expect(exportCard.textContent).toContain('For Silver certified units');
    (exportCard.querySelector('button') as HTMLButtonElement).click();
    await settle();
    const dialog = el.querySelector('.modal-content') as HTMLElement;
    expect(dialog.textContent).toContain('Export Booster');
    expect(dialog.textContent).toContain('Silver certified MSMEs');
    expect(dialog.textContent).toContain('Available once your unit is certified at Silver level.');
    expect(dialog.querySelector('a[href="https://scheme.example.org"]')).not.toBeNull();
  });

  it('unlocks a ZED-X incentive for a ZED-X certified unit (2026-11-16)', async () => {
    await render({ ZEDXStatus: 16 }, {}, 0, {
      builtIn: [],
      incentives: [
        { id: 58, title: 'Export Shield', highlight: null, details: 'D', department: 'MoMSME', contactPerson: 'Officer', email: 'o@msme.gov.in',
          mobileNo: '011', webLink: 'https://scheme.example.org', videoLink: null, applicableForBronze: false, applicableForSilver: false,
          applicableForGold: false, applicableForZEDX: true },
      ],
    });
    const card = [...el.querySelectorAll('.inc-card')].find((p) => p.textContent!.includes('Export Shield')) as HTMLElement;
    expect(card.classList).not.toContain('is-locked');
    expect(card.querySelector('.inc-chip')!.textContent!.trim()).toBe('Open');
    (card.querySelector('button') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.modal-content')!.textContent).toContain('ZED-X certified MSMEs');
  });

  it('shows ZED-X once the Admin enables it, with its own name, logo and text, greyed out while another level is in progress', async () => {
    const zedx = { code: 'ZEDX', name: 'ZED-X', description: 'Open to every MSME', comment: 'ZED-X: the sector-wise certification.', logoUrl: null,
      assessmentMode: 'Site', validityMonths: 36, fee: 75000 };
    const three = ['Bronze', 'Silver', 'Gold'].map((code) => ({ code, name: code, description: null, comment: null, logoUrl: `/Images/Dashboard/${code.toLowerCase()}.png`,
      assessmentMode: 'Site', validityMonths: 36, fee: null }));
    // Bronze in progress greys out Silver, Gold and ZED-X.
    await render({ BronzeStatus: 3, ZEDXStatus: 0 }, { IsZEDXPaymentDone: 0 }, 0, undefined, [...three, zedx]);
    const zcard = card('zedx');
    expect(zcard.querySelector('h5')!.textContent).toContain('ZED-X CERTIFICATION');
    expect(zcard.classList).toContain('plant-activity-disabled');
    expect(card('gold').classList).toContain('plant-activity-disabled');
    expect(zcard.querySelector('.inner2 img')!.getAttribute('src')).toBe('/Images/Dashboard/zedx.svg');
    expect(el.textContent).toContain('Apply for Bronze, Silver, Gold or ZED-X certification.');
    (zcard.querySelector('.panel-heading button') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.modal-content')!.textContent).toContain('ZED-X Certification');
    expect(el.querySelector('.modal-content')!.textContent).toContain('the sector-wise certification');
  });

  it('greys out Bronze, Silver and Gold while ZED-X is in progress, and opens ZED-X once Bronze is certified', async () => {
    const levels = ['Bronze', 'Silver', 'Gold', 'ZEDX'].map((code) => ({ code, name: code === 'ZEDX' ? 'ZED-X' : code, description: null, comment: null,
      logoUrl: null, assessmentMode: 'Site', validityMonths: 36, fee: null }));
    await render({ ZEDXStatus: 1 }, { IsZEDXPaymentDone: 1 }, 0, undefined, levels);
    for (const level of ['bronze', 'silver', 'gold']) expect(card(level).classList).toContain('plant-activity-disabled');
    expect(card('zedx').classList).not.toContain('plant-activity-disabled');
    fixture.destroy();

    await render({ BronzeStatus: 6, ZEDXStatus: 0 }, { IsBronzePaymentDone: 1 }, 0, undefined, levels);
    expect(card('zedx').classList).not.toContain('plant-activity-disabled');
    expect(card('silver').classList).not.toContain('plant-activity-disabled');
    fixture.destroy();

    // ZED-X certified: the highest level, the three stay closed.
    await render({ ZEDXStatus: 16 }, { IsZEDXPaymentDone: 1 }, 0, undefined, levels);
    for (const level of ['bronze', 'silver', 'gold']) expect(card(level).classList).toContain('plant-activity-disabled');
  });

  it('closes every level below the unit\'s highest certificate and says why (2026-12-17)', async () => {
    const levels = ['Bronze', 'Silver', 'Gold', 'ZEDX'].map((code) => ({ code, name: code === 'ZEDX' ? 'ZED-X' : code, description: null, comment: null,
      logoUrl: null, assessmentMode: 'Site', validityMonths: 36, fee: null }));
    // Gold-certified (ZEDMSME998351 locally): Bronze and Silver closed for good, ZED-X open.
    await render({ SilverStatus: 16, GoldStatus: 16 }, { IsSilverPaymentDone: 1, IsGoldPaymentDone: 1 }, 0, undefined, levels, {}, {}, undefined, NO_SCHEMES,
      { certifiedAt: 'Gold' });
    for (const level of ['bronze', 'silver']) {
      expect(card(level).classList).toContain('plant-activity-disabled');
      expect(card(level).querySelector('.lv-lock-note')!.textContent!.trim()).toBe('Not available: your unit is certified at Gold.');
    }
    expect(card('zedx').classList).not.toContain('plant-activity-disabled');
    fixture.destroy();

    // Silver-certified with an old Bronze (ZEDMSME998331): Bronze re-certification is not offered either.
    await render({ BronzeStatus: 6, SilverStatus: 16 }, { IsBronzePaymentDone: 1, IsSilverPaymentDone: 1 }, 1, undefined, levels,
      { ReCertificationLevel: 'Bronze' }, {}, undefined, NO_SCHEMES, { certifiedAt: 'Silver' });
    expect(card('bronze').querySelector('.lv-lock-note')!.textContent!.trim()).toBe('Not available: your unit is certified at Silver.');
    expect(card('bronze').textContent).not.toContain('Re-certification');
    // 2026-12-29 (only the current certificate is available): details stay, no Certificate button.
    expect(card('bronze').querySelector('.lv-actions')!.textContent!.trim()).toBe('View details');
    expect(card('silver').querySelector('.lv-actions')!.textContent).toContain('Certificate');
    expect(card('gold').classList).not.toContain('plant-activity-disabled');
  });

  it('keeps the lower levels closed after a higher certificate expired; a rejected one leaves them open (2026-12-18)', async () => {
    const levels = ['Bronze', 'Silver', 'Gold', 'ZEDX'].map((code) => ({ code, name: code === 'ZEDX' ? 'ZED-X' : code, description: null, comment: null,
      logoUrl: null, assessmentMode: 'Site', validityMonths: 60, fee: null }));
    // Silver certified once, expired now (no valid certificate: certifiedAt empty), its record read on the desktop path.
    await render({ SilverStatus: 16 }, { IsSilverPaymentDone: 1 }, 0, undefined, levels, {}, {}, undefined, NO_SCHEMES,
      { certifiedAt: null, heldAt: 'Silver', desktopPath: { Silver: true } });
    expect(card('bronze').classList).toContain('plant-activity-disabled');
    expect(card('bronze').querySelector('.lv-lock-note')!.textContent!.trim()).toBe('Not available: your unit is certified at Silver.');
    expect(card('gold').classList).not.toContain('plant-activity-disabled');
    fixture.destroy();

    // Silver rejected (its case archived as ZedId_D_n: no status, never certified): Bronze open.
    await render({}, {}, 0, undefined, levels, {}, {}, undefined, NO_SCHEMES,
      { certifiedAt: null, heldAt: null, lastRejected: { Silver: { record: 'ZEDMSME990001_D_3', on: '2026-12-18' } } });
    expect(card('bronze').classList).not.toContain('plant-activity-disabled');
    expect(card('bronze').querySelector('.lv-lock-note')).toBeNull();
  });

  it('leaves out a level the Admin opened to the other sector only, unless the unit already applied (2026-12-03)', async () => {
    const lv = (code: string, openTo: string | null = null) => ({ code, name: code, description: null, comment: null, logoUrl: null,
      assessmentMode: 'Site', validityMonths: 36, fee: null, openTo });
    const levels = [lv('Bronze'), lv('Silver', 'Manufacturing'), lv('Gold', 'Services')];
    await render({}, {}, 0, undefined, levels, {}, {}, undefined, NO_SCHEMES, { unitCategory: 'Manufacturing' });
    expect(card('bronze')).not.toBeNull();
    expect(card('silver')).not.toBeNull();
    expect(card('gold')).toBeNull();
    expect(el.textContent).toContain('Apply for Bronze or Silver certification.');
    fixture.destroy();

    // Already paid: the unit keeps its case.
    await render({}, { IsGoldPaymentDone: 1 }, 0, undefined, levels, {}, {}, undefined, NO_SCHEMES, { unitCategory: 'Manufacturing' });
    expect(card('gold')).not.toBeNull();
    fixture.destroy();

    // Sector type not known: every level.
    await render({}, {}, 0, undefined, levels);
    expect(card('gold')).not.toBeNull();
  });

  it('shows a level the Admin added (PLATINUM) as ZED-X: its card, apply and pay, details on the web, greyed out while another level runs', async () => {
    const lv = (code: string, name: string, more: object = {}) => ({ code, name, description: null, comment: null, logoUrl: null,
      assessmentMode: 'Site', validityMonths: 36, fee: null, ...more });
    const levels = [lv('Bronze', 'Bronze'), lv('Silver', 'Silver'), lv('Gold', 'Gold'),
      lv('PLATINUM', 'Platinum', { comment: 'Platinum: beyond Gold.', logoUrl: '/api/public/levels/PLATINUM/logo', assessmentMode: 'Desktop' })];
    await render({ PLATINUMStatus: 0 }, {}, 0, undefined, levels, {}, { PLATINUM: 50000 });
    const p = card('platinum');
    expect(p).not.toBeNull();
    expect(p.classList).toContain('panel-added');
    expect(p.querySelector('h5')!.textContent).toContain('PLATINUM CERTIFICATION');
    expect(p.querySelector('.inner2 img')!.getAttribute('src')).toBe('/api/public/levels/PLATINUM/logo');
    expect(p.textContent).toContain('Not started');
    expect(p.textContent).toContain('₹ 50,000');
    // Desktop assessment only: details, desktop, certified.
    expect([...p.querySelectorAll('.lv-steps-labels span')].map((x) => x.textContent!.trim())).toEqual(['Details', 'Desktop', 'Certified']);
    expect(el.textContent).toContain('Apply for Bronze, Silver, Gold or Platinum certification.');
    (p.querySelector('.panel-heading button') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.modal-content')!.textContent).toContain('Platinum Certification');
    expect(el.querySelector('.modal-content')!.textContent).toContain('beyond Gold');
    (el.querySelector('.modal-content button[aria-label="Close"], .modal-content .close, .modal-header button') as HTMLElement)?.click();
    await settle();

    // APPLY: disclaimer, instructions, then the payment of PLATINUM.
    (p.querySelector('.apply-btn') as HTMLElement).click();
    await settle();
    consent();
    await settle();
    button('Accept & proceed').click();
    await settle();
    button('Accept & proceed').click();
    await settle();
    http.expectOne('/api/msme/payments/PLATINUM/options').flush({
      certification: 'PLATINUM', withReward: null, rewardAvailable: false, udyamPan: 'ABCDE1234F',
      withoutReward: { Total: 59000, ApplicantContributionAfterSubsidy: 59000, NetPaybleTds15: 58000, NetPaybleTds75: 57000, SubsidyLabel: '' },
    });
    await settle();
    expect(el.textContent).toContain('Tax details');
    fixture.destroy();

    // Paid: basic information and documents on the web, as ZED-X.
    await render({ PLATINUMStatus: 1 }, { IsPLATINUMPaymentDone: 1 }, 0, undefined, levels);
    // 2026-11-14: no web entry; the details are entered in the ZED MSME app.
    expect(card('platinum').querySelector('a[href="/msme/entry/PLATINUM"]')).toBeNull();
    // While it runs, Bronze, Silver and Gold are greyed out.
    for (const level of ['bronze', 'silver', 'gold']) expect(card(level).classList).toContain('plant-activity-disabled');
    fixture.destroy();

    // Bronze in progress greys it out.
    await render({ BronzeStatus: 3, PLATINUMStatus: 0 }, { IsBronzePaymentDone: 1 }, 0, undefined, levels);
    expect(card('platinum').classList).toContain('plant-activity-disabled');
  });

  it('marks a certified level as completed and unlocks the incentives', async () => {
    await render({ SilverStatus: 16 }, { IsSilverPaymentDone: 1, LatestCertification: 'Silver', StateId: 9 });
    expect(card('silver').textContent).toContain('Certified');
    const states = [...el.querySelectorAll('a')].find((a) => a.getAttribute('href')?.includes('it=States'))!;
    expect(states.getAttribute('href')).toBe('/incentives?it=States&ct=Silver&id=9');
    expect(states.closest('.inc-card')!.classList).not.toContain('is-locked');
    // The unit card's current level, and the next steps: the incentives open now, and the next level (Gold) outlined.
    expect(el.querySelector('.uc-facts')!.textContent).toContain('Silver');
    expect([...el.querySelectorAll('.ns-card h3')].map((h) => h.textContent)).toEqual(['Avail your Silver incentives', 'Apply for Gold certification']);
    expect(card('gold').classList).not.toContain('is-rec');
  });

  it('has no feedback section for a certified unit; feedback is on the Feedback page only (2026-12-16)', async () => {
    await render({ SilverStatus: 16 }, { IsSilverPaymentDone: 1, LatestCertification: 'Silver', StateId: 9 });
    expect(el.querySelector('zed-dash-feedback, .fb-band')).toBeNull();
    expect(el.textContent).not.toContain('Your feedback');
    expect(http.match('/api/msme/feedback/pending').length).toBe(0);
  });

  it('shows when the current level was certified, its validity end and the next surveillance (2026-11-18)', async () => {
    const levels = ['Bronze', 'Silver', 'Gold'].map((code) => ({ code, name: code, description: null, comment: null, logoUrl: null, assessmentMode: 'Site',
      validityMonths: 60, fee: null, surveillance: { firstDueMonths: 18, count: 2, intervalMonths: 18 } }));
    // Certified two years ago: the visit of month 18 has passed, the one of month 36 is next.
    const now = new Date();
    const on = new Date(now.getFullYear() - 2, now.getMonth(), 1);
    const iso = `${on.getFullYear()}-${String(on.getMonth() + 1).padStart(2, '0')}-01`;
    const day = (d: Date) => formatDate(d, 'd MMM y', 'en-US');
    const fact = (i: number) => {
      const d = el.querySelectorAll('.uc-facts > div')[i];
      return [d.querySelector('dt')!.textContent!.trim(), d.querySelector('b, .uc-level')!.textContent!.trim(), d.querySelector('small')!.textContent!.trim()];
    };
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 }, 0, undefined, levels, {}, {}, { Bronze: iso });
    expect(fact(0)).toEqual(['Current level', 'Bronze', `Certified ${day(on)}`]);
    expect(fact(1)).toEqual(['Valid till', day(new Date(on.getFullYear() + 5, on.getMonth(), 1)), '5-year validity']);
    expect(fact(2)).toEqual(['Next surveillance', formatDate(new Date(on.getFullYear() + 3, on.getMonth(), 1), 'MMM y', 'en-US'), '2nd of 2 visits']);
    expect(card('bronze').querySelector('.lv-status')!.textContent!.trim()).toBe(`Certified · ${day(on)}`);
    // Silver is the recommended next level.
    expect(card('silver').classList).not.toContain('is-rec');
    fixture.destroy();

    // Without the date: as before.
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 }, 0, undefined, levels);
    expect(fact(0)).toEqual(['Current level', 'Bronze', 'Certified']);
    expect(fact(1)).toEqual(['Valid for', '5 years', 'from certification']);
    expect(fact(2)).toEqual(['Surveillance', 'Month 18, 36', '2 visits after certification']);
    expect(card('bronze').querySelector('.lv-status')!.textContent!.trim()).toBe('Certified');
  });

  // 2026-12-29 (the user's rule 31): "it will show upgraded ... You have to show the expired one ... Suspension also".
  it('shows Upgraded, Expired, Suspended or Withdrawn on a certified level\'s card and beside the current level', async () => {
    const levels = [{ code: 'Bronze', name: 'Bronze', assessmentMode: 'Desktop', orderNo: 10, validityMonths: 60 }, { code: 'Silver', name: 'Silver', assessmentMode: 'Onsite', orderNo: 20, validityMonths: 60 }];
    const dates = { Bronze: '2020-06-01', Silver: '2024-06-01' };
    const paid = { IsBronzePaymentDone: 1, IsSilverPaymentDone: 1 };
    const chip = (level: string) => card(level).querySelector('.lv-status')!.textContent!.trim();
    for (const [status, word] of [['EXPIRED', 'Expired'], ['SUSPENDED', 'Suspended'], ['WITHDRAWN', 'Withdrawn']]) {
      await render({ BronzeStatus: 6, SilverStatus: 16 }, paid, 0, undefined, levels, {}, {}, dates, undefined, { certificateStatus: { Bronze: 'UPGRADED', Silver: status } });
      expect(chip('bronze')).toBe('Upgraded');
      expect(chip('silver')).toBe(word);
      expect(el.querySelector('.uc-facts > div small')!.textContent!.trim()).toBe(`Certified 1 Jun 2024 · ${word}`);
      fixture.destroy();
    }
    await render({ BronzeStatus: 6, SilverStatus: 16 }, paid, 0, undefined, levels, {}, {}, dates, undefined, { certificateStatus: { Bronze: 'UPGRADED', Silver: 'ACTIVE' } });
    expect(chip('silver')).toBe('Certified · 1 Jun 2024');
  });

  it('leaves the joining reward out of My Incentives while the Admin has switched it off (2026-12-03)', async () => {
    const incentives = { builtIn: [{ card: 'JOINING_REWARD', title: 'Joining Reward', highlight: 'Rs. 10,000/-', details: 'D', active: false }], incentives: [] };
    await render({}, {}, 0, incentives, [], {}, { Gold: 21240 }, undefined, NO_SCHEMES, { joiningRewardOn: false });
    expect([...el.querySelectorAll('.inc-card')].some((c) => c.textContent!.includes('Joining Reward'))).toBe(false);
    (card('gold').querySelector('.apply-btn') as HTMLElement).click();
    await settle();
    expect(el.querySelector('.pd-rail')!.textContent).not.toContain('Joining Reward');
  });

  it('hides the Joining Reward card while the reward is switched off in Payments, even with its card active (2026-12-18)', async () => {
    const incentives = { builtIn: [{ card: 'JOINING_REWARD', title: 'Joining Reward', highlight: 'Rs. 10,000/-', details: 'D', active: true }], incentives: [] };
    await render({}, {}, 0, incentives, [], {}, { Gold: 21240 }, undefined, NO_SCHEMES, { joiningRewardOn: false });
    expect([...el.querySelectorAll('.inc-card')].some((c) => c.textContent!.includes('Joining Reward'))).toBe(false);
    await render({}, {}, 0, { ...incentives, builtIn: [{ ...incentives.builtIn[0], active: false }] }, [], {}, { Gold: 21240 }, undefined, NO_SCHEMES);
    expect([...el.querySelectorAll('.inc-card')].some((c) => c.textContent!.includes('Joining Reward'))).toBe(false);
    await render({}, {}, 0, incentives, [], {}, { Gold: 21240 }, undefined, NO_SCHEMES);
    expect([...el.querySelectorAll('.inc-card')].some((c) => c.textContent!.includes('Joining Reward'))).toBe(true);
  });

  it('walks the apply flow: disclaimer, instructions, then the payment step', async () => {
    await render({}, {}, 0, undefined, [], {}, { Gold: 21240 });
    (card('gold').querySelector('.apply-btn') as HTMLElement).click();
    await settle();
    // 2026-11-17 (the user's design): the page head, step 1 of the four-step tracker, the Admin's disclaimer and the right rail.
    expect(el.querySelector('.ph-title')!.textContent).toBe('Apply for Gold Certification');
    expect(el.querySelector('.ph-sub')!.textContent).toContain('Step 1 of 4');
    expect([...el.querySelectorAll('.st-label')].map((s) => s.textContent)).toEqual(['Disclaimer', 'Fee & tax details', 'Payment', 'Confirmation']);
    expect(el.textContent).toContain('Disclaimer / declaration');
    expect(keys()).toEqual([
      'msme.certification.payment.disclaimer', 'msme.certification.payment.disclaimer.firstCertification', 'msme.certification.payment.disclaimer.closing',
    ]);
    const rail = el.querySelector('.pd-rail')!;
    expect(rail.textContent).toContain('Gold Certification');
    expect(rail.textContent).toContain('Acme Castings · ZEDMSME000001');
    expect(rail.textContent).toContain('₹ 21,240');
    expect(rail.textContent).toContain('Desktop check and site visit');
    // 2026-12-23 (the user's design): no "Key points at a glance", no milestone bar (handholding only).
    expect(el.textContent).not.toContain('Key points at a glance');
    expect(rail.querySelector('.pd-parts')).toBeNull();
    expect(el.textContent).toContain('Nothing is charged at this step.');

    // The explicit consent comes first.
    expect(button('Tick the box to proceed').hasAttribute('disabled')).toBe(true);
    consent();
    await settle();
    button('Accept & proceed').click();
    await settle();
    expect(el.textContent).toContain('Instructions');
    expect(keys()).toEqual(['msme.certification.payment.instructions']);

    button('Accept & proceed').click();
    await settle();
    http.expectOne('/api/msme/payments/Gold/options').flush({
      certification: 'Gold', withReward: null, rewardAvailable: false, udyamPan: 'ABCDE1234F',
      withoutReward: { Total: 90000, ApplicantContributionAfterSubsidy: 21240, NetPaybleTds15: 20880, NetPaybleTds75: 19440, SubsidyLabel: '(80%)' },
    });
    await settle();
    expect(el.textContent).toContain('Tax details');
    expect(el.textContent).toContain('21,240.00');
    expect(el.querySelector('.ph-sub')!.textContent).toContain('Step 2 of 4');
    expect(el.querySelector('#billTitle')!.closest('section')!.textContent).toContain('Acme Castings');

    // Back to disclaimer, then Back to dashboard.
    button('← Back to disclaimer').click();
    await settle();
    expect(el.textContent).toContain('Disclaimer / declaration');
    button('← Back to dashboard').click();
    await settle();
    expect(el.querySelector('#certifications')).not.toBeNull();
    expect(el.querySelector('#incentives')).not.toBeNull();
  });

  it('opens the apply flow from a direct link (?apply=Silver) only when the level may be applied for', async () => {
    await TestBed.inject(Router).navigateByUrl('/?apply=silver');
    await render({});
    expect(el.querySelector('.ph-title')!.textContent).toBe('Apply for Silver Certification');
    fixture.destroy();

    // Silver already paid: the dashboard stays.
    await render({ SilverStatus: 3 }, { IsSilverPaymentDone: 1 });
    expect(el.querySelector('.pd-rail')).toBeNull();
    expect(el.querySelector('#certifications')).not.toBeNull();
  });

  it('leaves out the first-certification points of the disclaimer for a re-certification', async () => {
    await render({}, {}, 1);
    (card('gold').querySelector('.apply-btn') as HTMLElement).click();
    await settle();
    expect(keys()).toEqual(['msme.certification.payment.disclaimer', 'msme.certification.payment.disclaimer.closing']);
  });

  it('asks to renew a level by its last valid day, and keeps the renewed certificate as the current level (2026-12-17)', async () => {
    const levels = ['Bronze', 'Silver', 'Gold', 'ZEDX'].map((code) => ({ code, name: code === 'ZEDX' ? 'ZED-X' : code, description: null, comment: null,
      logoUrl: null, assessmentMode: 'Site', validityMonths: 36, fee: null }));
    const titles = () => [...el.querySelectorAll('.ns-card h3')].map((h) => h.textContent!.trim());
    // Gold certified 17 May 2024 and its renewal open (6 months before 17 May 2027, the certificate's own last day).
    await render({ SilverStatus: 16, GoldStatus: 16 }, { IsSilverPaymentDone: 1, IsGoldPaymentDone: 1 }, 1, undefined, levels,
      { ReCertificationLevel: 'Gold' }, {}, { Silver: '2023-11-17', Gold: '2024-05-17' }, NO_SCHEMES, { certifiedAt: 'Gold' });
    expect(titles()).toContain('Renew your Gold certificate by 17 May 2027');
    fixture.destroy();

    // Renewal paid: the new Gold case runs (1), the kept certificate (certifiedAt) is still the unit's level until it ends.
    await render({ SilverStatus: 16, GoldStatus: 1 }, { IsSilverPaymentDone: 1, IsGoldPaymentDone: 1 }, 2, undefined, levels,
      { ReCertificationLevel: 'Gold' }, {}, { Silver: '2023-11-17', Gold: '2024-05-17' }, NO_SCHEMES, { certifiedAt: 'Gold' });
    expect(titles().some((x) => x.startsWith('Renew your'))).toBe(false);
    expect(titles()).not.toContain('Avail your Silver incentives');
    expect(el.querySelector('.uc-facts .uc-level')!.textContent!.trim()).toBe('Gold');
  });

  it('keeps a disabled level\'s valid-till while the unit holds it (2026-12-18, Admin review V10), without a renewal the server refuses (2026-12-29)', async () => {
    // Gold disabled by the Admin: api/public/levels lists Bronze and Silver only; the server still sends Gold's last day.
    const levels = ['Bronze', 'Silver'].map((code) => ({ code, name: code, description: null, comment: null, logoUrl: null, assessmentMode: 'Site',
      validityMonths: 60, fee: null }));
    const titles = () => [...el.querySelectorAll('.ns-card h3')].map((h) => h.textContent!.trim());
    await render({ SilverStatus: 16, GoldStatus: 16 }, { IsSilverPaymentDone: 1, IsGoldPaymentDone: 1 }, 1, undefined, levels,
      { ReCertificationLevel: 'Gold' }, {}, { Silver: '2023-11-17', Gold: '2024-05-17' }, NO_SCHEMES,
      { certifiedAt: 'Gold', validTill: { Silver: '2028-11-17', Gold: '2029-05-17' } });
    expect(el.querySelector('.uc-facts .uc-level')!.textContent!.trim()).toBe('Gold');
    expect(el.querySelector('.uc-facts')!.textContent).toContain('17 May 2029');
    expect(titles().some((x) => x.startsWith('Renew your'))).toBe(false);
  });

  it('keeps the card of a running application at a level the Admin switched off (2026-12-29, rule 14)', async () => {
    const levels = ['Bronze', 'Gold'].map((code) => ({ code, name: code, description: null, comment: null, logoUrl: null, assessmentMode: 'Site',
      validityMonths: 60, fee: null }));
    // Silver switched off: this unit has paid and is being assessed there.
    await render({ BronzeStatus: 6, SilverStatus: 3 }, { IsBronzePaymentDone: 1, IsSilverPaymentDone: 1 }, 0, undefined, levels);
    expect(card('silver')).toBeTruthy();
    expect(el.querySelectorAll('.level-grid .stepper').length).toBe(3);
  });

  it('does not show a level the Admin switched off to a unit that has not started there (2026-12-29, rule 14)', async () => {
    const levels = ['Bronze', 'Gold'].map((code) => ({ code, name: code, description: null, comment: null, logoUrl: null, assessmentMode: 'Site',
      validityMonths: 60, fee: null }));
    await render({}, {}, 0, undefined, levels);
    expect(card('silver')).toBeNull();
    expect(card('bronze')).toBeTruthy();
    expect(card('gold')).toBeTruthy();
  });

  // 2026-12-29 (old-versus-new rules, row 10): every payment at every level, never only the latest.
  it('lists every benefit received by level in a pop-up, with the claims in progress and the joining reward apart', async () => {
    benefits = {
      payments: [
        paid('1', 'FA', 'Financial Assistance', 'Bronze', 45000),
        paid('2', 'FA', 'Financial Assistance', 'Silver', 50000),
        paid('3', 'TU_DIRECT', 'Technology Upgradation', 'Silver', 268750.5, { approved: 300000, category: 'LED lighting, Solar rooftop' }),
        paid('4', 'FA', 'Financial Assistance', 'ZEDX', null, { category: null, paidOn: null, reference: null }),
      ],
      running: [{ key: '9', code: 'TU_DIRECT', scheme: 'Technology Upgradation', level: 'Gold', status: 'verification', appliedOn: '2026-12-09', amount: 120000 }],
      rewards: [{ level: 'Bronze', amount: 10000, usedOn: '2024-01-05', fee: 'certification' }],
    };
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 });
    const button = el.querySelector('#benefitsReceived') as HTMLButtonElement;
    expect(button.textContent!.replace(/\s+/g, ' ').trim()).toBe('Benefits received (4)');
    button.click();
    await settle();
    const pop = el.querySelector('.modal-content') as HTMLElement;
    const text = (e: Element | null) => e!.textContent!.replace(/[\s\u00a0]+/g, ' ').trim();
    expect(text(pop.querySelector('.bn-total'))).toContain('₹ 3,63,750.50');
    expect(text(pop.querySelector('.bn-total'))).toContain('4 payments');
    expect([...pop.querySelectorAll('.bn-level')].map((g) => g.getAttribute('data-level'))).toEqual(['Bronze', 'Silver', 'ZEDX']);
    const silver = pop.querySelector('[data-level="Silver"]')!;
    expect(text(silver.querySelector('header'))).toContain('2 payments · ₹ 3,18,750.50');
    const tu = silver.querySelectorAll('.bn-pay')[1];
    for (const v of ['Technology Upgradation', '₹ 2,68,750.50', 'Approved ₹ 3,00,000', 'LED lighting, Solar rooftop', '4 Mar 2025', 'UTR-3']) expect(text(tu)).toContain(v);
    expect(text(silver.querySelectorAll('.bn-pay')[0])).not.toContain('Approved');
    // The old portal did not record the facts of this one.
    expect(text(pop.querySelector('[data-level="ZEDX"]')).match(/Not recorded/g)!.length).toBe(4);
    expect(text(pop.querySelector('.bn-without'))).toBe('No benefit received at: Gold');
    const rows = [...pop.querySelectorAll('.bn-row')].map(text);
    expect(rows.length).toBe(2);
    for (const v of ['Gold', 'Applied on 9 Dec 2026', 'Under verification', 'Eligible amount ₹ 1,20,000']) expect(rows[0]).toContain(v);
    for (const v of ['Joining Reward', 'Certification fee, 5 Jan 2024', '₹ 10,000', 'Not a bank payment']) expect(rows[1]).toContain(v);
  });

  it('says when no benefit was received yet, and offers to try again when the list cannot be read', async () => {
    await render({});
    const button = el.querySelector('#benefitsReceived') as HTMLButtonElement;
    expect(button.textContent!.trim()).toBe('Benefits received');
    button.click();
    await settle();
    expect(el.querySelector('.modal-content')!.textContent).toContain('No benefit received yet');
    const page = fixture.componentInstance as unknown as { benefits: { set(v: null): void }; loadBenefits(): Promise<void> };
    page.benefits.set(null);
    const again = page.loadBenefits();
    http.expectOne('/api/msme/benefits').flush({ title: 'The list could not be read.' }, { status: 500, statusText: 'Error' });
    await again;
    await settle();
    (el.querySelector('.modal-content .alert button') as HTMLButtonElement).click();
    http.expectOne('/api/msme/benefits').flush({ payments: [], running: [], rewards: [] });
    await settle();
    expect(el.querySelector('.modal-content')!.textContent).toContain('No benefit received yet');
  });

  it('offers Bronze re-certification to every unit it is enabled for', async () => {
    await render({ BronzeStatus: 6 }, {}, 1, undefined, [], { ReCertificationLevel: 'Bronze' });
    expect(card('bronze').textContent).toContain('Re-certification');
    expect(card('silver').textContent).not.toContain('Re-certification');
  });

  it('gives each incentive its status, and puts surveillance, incentives, the next level and handholding in the next steps', async () => {
    const chip = (title: string) => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === title)!
      .querySelector('.inc-chip')!.textContent!.trim();
    const eligible = { IsEligibleForFinancial: 1, IsEligibleForBenefits: 1 };
    await render({ BronzeStatus: 6, ConsultancyStatus: 2, TechnologyUpgradationStatus: 0, FinancialAssistanceStatus: 1 },
      { IsBronzePaymentDone: 1, IsCouponUsed: 1, BronzeDashboardSurStatus: 1, IsSurBronzePaymentDone: 0 }, 0, undefined, [], eligible);
    expect(chip('Joining Reward')).toBe('Availed');
    expect(chip('Financial Assistance')).toBe('Open');
    expect(chip('Handholding Support')).toBe('In progress');
    expect(chip('Technology Upgradation')).toBe('Availed');
    expect(chip('Ministry of MSME')).toBe('Open');
    // Three next steps at most, most urgent first.
    const steps = [...el.querySelectorAll('.ns-card')];
    expect(steps.map((c) => c.querySelector('h3')!.textContent)).toEqual(['Bronze surveillance due', 'Avail your Bronze incentives', 'Apply for Silver certification']);
    expect(steps[0].querySelector('a')!.getAttribute('href')).toBe('/msme/surveillance-payment/Bronze');
    // The unit card: the current level and its surveillance due now.
    const facts = el.querySelector('.uc-facts') as HTMLElement;
    expect(facts.textContent).toContain('Bronze');
    expect(facts.textContent).toContain('Due now');
    expect(facts.querySelector('a')!.getAttribute('href')).toBe('/msme/surveillance-payment/Bronze');
    // The joining reward's details show it availed.
    const joining = [...el.querySelectorAll('.inc-card')].find((c) => c.textContent!.includes('Joining Reward'))!;
    (joining.querySelector('button') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.modal-content .dp-chip')!.textContent).toContain('Availed');
    fixture.destroy();

    await render({ BronzeStatus: 6, ConsultancyStatus: 2 }, { IsBronzePaymentDone: 1, BronzeDashboardSurStatus: 0 }, 0, undefined, [], eligible);
    const last = [...el.querySelectorAll('.ns-card')].pop()!;
    expect(last.querySelector('h3')!.textContent).toBe('Continue handholding');
    expect(last.querySelector('a')!.getAttribute('href')).toBe('/msme/handholding');
  });

  // 2026-11-30 (zedv3): a Bronze certified after its onsite visit is at 16; it showed "under assessment" and Handholding locked.
  it('counts a Bronze with a visit as certified at 16 and opens handholding', async () => {
    const chip = (title: string) => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === title)!
      .querySelector('.inc-chip')!.textContent!.trim();
    const eligible = { IsEligibleForBenefits: 1 };
    const site = { desktopPath: { Bronze: false, Silver: false, Gold: false } };
    await render({ BronzeStatus: 16 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], eligible, {}, undefined, NO_SCHEMES, site);
    expect(card('bronze').textContent).toContain('Certified');
    expect(chip('Handholding Support')).toBe('Open');
    expect(el.textContent).not.toContain('under assessment');
    expect(card('silver').classList).not.toContain('plant-activity-disabled');
    fixture.destroy();

    // On its way to the visit (desktop approved, 6): in progress, not certified; Silver waits.
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], eligible, {}, undefined, NO_SCHEMES, site);
    expect(card('bronze').textContent).toContain('In progress');
    expect(chip('Handholding Support')).not.toBe('Open');
    expect(card('silver').classList).toContain('plant-activity-disabled');
    fixture.destroy();

    // A Desktop-only Silver is certified at 6.
    await render({ BronzeStatus: 0, SilverStatus: 6 }, { IsSilverPaymentDone: 1 }, 0, undefined, [], eligible, {}, undefined, NO_SCHEMES,
      { desktopPath: { Bronze: true, Silver: true, Gold: false } });
    expect(card('silver').textContent).toContain('Certified');
    expect(chip('Handholding Support')).toBe('Open');
  });

  // 2026-11-20 (the product owner): the Financial Assistance card opens the framework's scheme; the old page only for an
  // application made there that is still in progress; a paid Silver showed "Nil, fully subsidised".
  it('opens the financial assistance scheme from its card, the old page for an application in progress there, and says a paid level is paid', async () => {
    const fa = () => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === 'Financial Assistance') as HTMLElement;
    const chip = () => fa().querySelector('.inc-chip')!.textContent!.trim();
    const eligible = { IsEligibleForFinancial: null, IsEligibleForBenefits: 1 };
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], eligible);
    expect(chip()).toBe('Open');
    expect(fa().querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/incentive-schemes/FA');
    fixture.destroy();
    // Locked by the server with its reason (here: blocked for financial assistance).
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], eligible, {}, undefined,
      { ...NO_SCHEMES, fa: { scheme: schemeTile('FA', 'locked', { note: 'financialBlocked' }), legacy: false } });
    expect(chip()).toBe('Locked');
    expect(fa().textContent).toContain('Financial assistance is not available for your unit');
    fixture.destroy();
    // An application made on the old page, still in progress: View opens the old page.
    await render({ BronzeStatus: 6 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], eligible, {}, undefined,
      { ...NO_SCHEMES, fa: { scheme: schemeTile('FA', 'locked', { note: 'legacyInProgress' }), legacy: true } });
    expect(chip()).toBe('In progress');
    expect(fa().querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/financial-assistance');
    fixture.destroy();
    // Without the scheme (not readable): an application made before shows availed; blocked or without benefits stays locked.
    const none = { ...NO_SCHEMES, fa: { scheme: null, legacy: false } };
    await render({ BronzeStatus: 6, FinancialAssistanceStatus: 0, LevelOfCertificationForFa: 'Bronze' }, { IsBronzePaymentDone: 1 }, 0, undefined, [], eligible, {}, undefined, none);
    expect(chip()).toBe('Availed');
    fixture.destroy();
    await render({ BronzeStatus: 6, FinancialAssistanceStatus: 0, LevelOfCertificationForFa: 'Bronze' }, { IsBronzePaymentDone: 1 }, 0, undefined, [], { IsEligibleForBenefits: 0 }, {}, undefined, none);
    expect(chip()).toBe('Locked');
    fixture.destroy();
    await render({ BronzeStatus: 3, FinancialAssistanceStatus: 0 }, {}, 0, undefined, [], {}, {}, undefined, none);
    expect(chip()).toBe('Locked');
    expect(el.textContent).toContain('Unlocks once your unit is certified');
    fixture.destroy();

    const levels = ['Bronze', 'Silver'].map((code) => ({ code, name: code, description: null, comment: null, logoUrl: null, assessmentMode: 'Site',
      validityMonths: 60, fee: null, surveillance: null }));
    await render({ BronzeStatus: 6, SilverStatus: 3 }, { IsBronzePaymentDone: 1, IsSilverPaymentDone: true }, 0, undefined, levels, {}, { Bronze: 0, Silver: 0 });
    const fee = (code: string) => [...card(code).querySelectorAll('.lv-facts > div')].map((d) => d.textContent!.replace(/\s+/g, ' ').trim())
      .find((x) => x.startsWith('Your fee'));
    expect(fee('silver')).toBe('Your feePaidpayment received');
  });

  it('shows the certification steps from the Texts', async () => {
    await render({});
    expect([...el.querySelectorAll('.cert-steps .step-details zed-text')].map((t) => t.getAttribute('data-key'))).toEqual(
      [1, 2, 3, 4, 5].map((n) => `msme.dashboard.certificationSteps.${n}`),
    );
  });

  it("shows the Admin's page wording (Texts → Page wording), the standard wording for the rest (2026-11-19)", async () => {
    setPageTexts([
      { key: 'msme.dashboard.nextSteps.title', enabled: true, html: 'What to do next' },
      { key: 'msme.dashboard.welcome', enabled: true, html: 'Hello, {name}' },
      { key: 'msme.dashboard.chip.notStarted', enabled: true, html: 'Not applied' },
      { key: 'msme.dashboard.levelCard.applyButton', enabled: true, html: 'Start' },
    ]);
    try {
      await render({});
      expect(el.querySelector('zed-page-head .ph-title')!.textContent).toBe('Hello, Acme Castings');
      expect(el.querySelector('.dash-label')!.textContent).toBe('What to do next');
      expect(card('silver').textContent).toContain('Not applied');
      expect(card('bronze').querySelector('.apply-btn')!.textContent!.trim()).toBe('Start');
      expect(el.textContent).toContain('My Certifications');
    } finally {
      setPageTexts([]);
    }
  });

  // 2026-11-20 (incentive schemes): the Admin's schemes after the built-in cards, the direct Technology Upgradation scheme and
  // the Financial Assistance card's "Activates after".
  it('shows each scheme with its state and action after the built-in cards', async () => {
    const tile = (title: string) => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === title) as HTMLElement;
    await render({ BronzeStatus: 6 }, {}, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined, {
      ...NO_SCHEMES,
      schemes: [
        schemeTile('OPEN'), schemeTile('DRAFT', 'open', { applicationId: 4 }), schemeTile('RUN', 'progress', { applicationId: 5 }),
        schemeTile('HOLD', 'onhold', { applicationId: 6 }), schemeTile('PAID', 'availed', { applicationId: 7 }),
        schemeTile('LOCK', 'locked', { note: 'notCertified', activationLevels: ['Silver', 'Gold'] }),
      ],
    });
    const titles = [...el.querySelectorAll('.inc-card h4')].map((h) => h.textContent!.trim());
    expect(titles.indexOf('Scheme OPEN')).toBe(titles.indexOf('Technology Upgradation') + 1);
    const action = (title: string) => tile(title).querySelector('.inc-foot a') as HTMLAnchorElement | null;
    expect(action('Scheme OPEN')!.textContent).toContain('Apply');
    expect(action('Scheme OPEN')!.getAttribute('href')).toBe('/msme/incentive-schemes/OPEN');
    expect(action('Scheme DRAFT')!.textContent).toContain('Continue');
    expect(action('Scheme RUN')!.textContent).toContain('View');
    expect(tile('Scheme RUN').querySelector('.inc-chip')!.textContent!.trim()).toBe('In progress');
    expect(tile('Scheme HOLD').querySelector('.inc-chip')!.textContent!.trim()).toBe('On hold');
    expect(tile('Scheme PAID').querySelector('.inc-chip')!.textContent!.trim()).toBe('Availed');
    expect(tile('Scheme LOCK').classList).toContain('is-locked');
    expect(action('Scheme LOCK')).toBeNull();
    expect(tile('Scheme LOCK').textContent).toContain('Opens after Silver, Gold certification');
  });

  it('opens the direct Technology Upgradation scheme when the card needs no recommendation', async () => {
    const tu = () => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === 'Technology Upgradation') as HTMLElement;
    // Without a recommendation (TechnologyUpgradationStatus empty) the old rule locks it; the direct scheme opens it.
    await render({ BronzeStatus: 6 }, {}, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined,
      { ...NO_SCHEMES, tu: { direct: true, scheme: schemeTile('TU_DIRECT', 'open') } });
    expect(tu().querySelector('.inc-chip')!.textContent!.trim()).toBe('Open');
    expect(tu().querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/incentive-schemes/TU_DIRECT');
    fixture.destroy();

    await render({ BronzeStatus: 6, TechnologyUpgradationStatus: 1 }, {}, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined, NO_SCHEMES);
    expect(tu().querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/technology-upgradation');
  });

  it('follows the Technology Upgradation toggle both ways', async () => {
    const tu = () => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === 'Technology Upgradation') as HTMLElement;
    // Direct, with an application of the consultant-recommended flow in progress: it continues on the old page.
    await render({ BronzeStatus: 6, TechnologyUpgradationStatus: 1 }, {}, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined,
      { ...NO_SCHEMES, tu: { direct: true, scheme: schemeTile('TU_DIRECT', 'locked', { note: 'legacyInProgress' }), legacy: true } });
    expect(tu().querySelector('.inc-chip')!.textContent!.trim()).toBe('In progress');
    expect(tu().querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/technology-upgradation');
    fixture.destroy();
    // Back on the recommendation, a direct application not final still shows, to be followed on its page.
    await render({ BronzeStatus: 6 }, {}, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined,
      { ...NO_SCHEMES, tu: { direct: false, scheme: schemeTile('TU_DIRECT', 'progress', { applicationId: 8 }), legacy: false } });
    expect(tu().querySelector('.inc-chip')!.textContent!.trim()).toBe('In progress');
    expect(tu().querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/incentive-schemes/TU_DIRECT');
    fixture.destroy();
    // A locked reason of the framework (the highest certificate suspended) is worded on the card.
    await render({ BronzeStatus: 6 }, {}, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined,
      { ...NO_SCHEMES, tu: { direct: true, scheme: schemeTile('TU_DIRECT', 'locked', { note: 'certificateSuspended', certificateLevel: 'Silver' }), legacy: false } });
    expect(tu().textContent).toContain('Your Silver certificate is suspended. This opens again once the certificate is active.');
  });

  // 2026-12-29 (the user: "existing certificate active must be there ... if the applicant started the handholding or applied for any
  // incentives, after that the certificate is suspended or withdrawn, do not stop the process"; expired alike).
  const tile = (title: string) => [...el.querySelectorAll('.inc-card')].find((c) => c.querySelector('h4')!.textContent!.trim() === title) as HTMLElement;
  const chipOf = (title: string) => tile(title).querySelector('.inc-chip')!.textContent!.trim();

  it('locks every benefit with the reason while the current certificate is not active', async () => {
    for (const [status, words] of [['SUSPENDED', 'Your Silver certificate is suspended.'], ['WITHDRAWN', 'Your Silver certificate has been withdrawn.'], ['EXPIRED', 'Your Silver certificate has expired.']]) {
      for (const flag of [1, 0]) { // the certificate's jobs clear the flag too
        await render({ BronzeStatus: 6, SilverStatus: 16, TechnologyUpgradationStatus: 1 }, {}, 0, undefined, [], { IsEligibleForBenefits: flag }, {}, undefined, NO_SCHEMES,
          { certificate: { level: 'Silver', status } });
        for (const title of ['Handholding Support', 'Technology Upgradation']) {
          expect(tile(title).textContent).toContain(words);
          expect(tile(title).querySelector('.inc-foot a')).toBeNull();
        }
        fixture.destroy();
      }
    }
  });

  it('keeps a started handholding and a started application open after the certificate is withdrawn, and opens all again once active', async () => {
    const withdrawn = { certificate: { level: 'Silver', status: 'WITHDRAWN' } };
    await render({ BronzeStatus: 6, SilverStatus: 16, TechnologyUpgradationStatus: 1, ConsultancyStatus: 1 }, {}, 0, undefined, [], { IsEligibleForBenefits: 0 }, {}, undefined,
      { ...NO_SCHEMES, tu: { direct: false, scheme: null, legacy: true } }, withdrawn);
    expect(chipOf('Handholding Support')).toBe('In progress');
    expect(tile('Handholding Support').querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/handholding');
    expect(tile('Technology Upgradation').querySelector('.inc-foot a')!.getAttribute('href')).toBe('/msme/technology-upgradation');
    fixture.destroy();
    // While renewing, the unit's own record starts again: the certificate still valid keeps handholding open.
    await render({ BronzeStatus: 1 }, { IsBronzePaymentDone: 1 }, 0, undefined, [], { IsEligibleForBenefits: 1 }, {}, undefined, NO_SCHEMES, { certificate: { level: 'Bronze', status: 'ACTIVE' } });
    expect(chipOf('Handholding Support')).toBe('Open');
  });
});
