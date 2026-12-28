import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { HandholdingPage } from './handholding';
import { HandholdingCost, HandholdingSummary, LevelState } from './handholding.api';

const API = '/api/msme/handholding';

function level(certification: 'Silver' | 'Gold' | 'ZEDX', overrides: Partial<LevelState> = {}): LevelState {
  return { certification, enabled: true, milestonesStarted: 0, nextMilestone: 1, canPay: true, refusal: null, awaitingAcceptance: null, ...overrides };
}

function summary(status: Record<string, number | string> = {}, levels: LevelState[] = [level('Silver'), level('Gold', { enabled: false, canPay: false }), level('ZEDX', { enabled: false, canPay: false, lockCode: 'zedx' })]): HandholdingSummary {
  return {
    msme: { ZedId: 'ZEDMSME000001', EnterpriseName: 'Acme', EnterpriseType: 'Micro', RegistrationType: 'UDYAM', PledgeOn: 'May 1, 2024', IsSilverPaymentDone: 0, IsGoldPaymentDone: 0 },
    basicInfo: { UdyogAadharNo: 'UDYAM-UP-29-0003915' },
    status: { EnableSilver: 1, EnableGold: 0, SilverStatus: 0, SilverStatusOfNc: 0, ...status },
    levels,
  };
}

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('HandholdingPage', () => {
  let fixture: ComponentFixture<HandholdingPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let router: Router;

  const settled = () => settle(fixture);
  const find = (selector: string, label: string) =>
    [...el.querySelectorAll(selector)].find((b) => b.textContent!.trim().startsWith(label)) as HTMLElement | undefined;
  const cards = () => [...el.querySelectorAll('.hh-card')] as HTMLElement[];
  const card = (code: string) => el.querySelector(`.hh-card[data-level="${code}"]`) as HTMLElement | null;
  const milestoneApplies = () => [...el.querySelectorAll('button.ms-apply')] as HTMLButtonElement[];
  const msTitle = () => el.querySelector('#hh-ms-title')?.textContent?.trim();

  const costRequests = () => http.match((q) => q.url.startsWith('/api/msme/consultancy-payments/') && q.url.endsWith('/cost'));

  async function open(data: HandholdingSummary = summary(), levelParam?: string, caseStudy = false, cost: HandholdingCost | null = null) {
    fixture = TestBed.createComponent(HandholdingPage);
    if (levelParam !== undefined) fixture.componentRef.setInput('level', levelParam);
    el = fixture.nativeElement;
    await settled();
    http.expectOne(API).flush(data);
    await settled();
    // 2026-12-17: a finished level asks whether its case study opens (Admin → Case Study Settings).
    for (const r of http.match((q) => q.url.startsWith('/api/msme/case-study/available/'))) r.flush({ available: caseStudy });
    // 2026-12-17: the selected level's own fee (Admin → Payments) for the cost box.
    for (const r of costRequests()) r.flush(cost);
    await settled();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [HandholdingPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    window.scrollTo = () => undefined;
  });

  afterEach(() => {
    for (const r of costRequests()) r.flush(null);
    http.verify();
  });

  it('2026-12-16: shows Silver, Gold and ZED-X; a level not open is disabled with its reason; the open one\'s milestones below', async () => {
    await open();
    expect(el.querySelector('.ph-title')!.textContent).toContain('Handholding support');
    expect(el.querySelector('.ph-crumb')!.textContent).toContain('Incentives');
    expect(cards().map((c) => c.dataset['level'])).toEqual(['Silver', 'Gold', 'ZEDX']);
    expect(card('Silver')!.querySelector('.hh-name')!.textContent).toBe('Silver');
    expect(card('Gold')!.classList).toContain('is-locked');
    expect(card('Gold')!.querySelector('.hh-apply')).toBeNull();
    expect((card('Gold')!.querySelector('.hh-pick') as HTMLButtonElement).disabled).toBe(true);
    expect(card('ZEDX')!.querySelector('[data-locked]')!.textContent).toContain('Opens when your unit is ZED Gold certified.');
    expect(card('Silver')!.querySelector('.hh-chip')!.textContent).toContain('Not started');
    expect([...card('Silver')!.querySelectorAll('.hh-track .lbl')].map((l) => l.textContent)).toEqual(['Baseline', 'Review 1', 'Review 2', 'Complete']);
    // The only level is outlined and its milestones are shown on the same page.
    expect(card('Silver')!.classList).toContain('is-active');
    expect(msTitle()).toBe('Silver handholding: milestones');
    expect(el.querySelectorAll('li.milestone').length).toBe(3);
    expect(el.textContent).toContain('Handholding closed');
    // Cost and subsidy in the right column; no consultant card (the data names none).
    expect(el.textContent).toContain('Cost and subsidy');
    expect(el.textContent).toContain('Subsidy (Micro)');
    expect(el.textContent).toContain('Shown before you pay');
    expect(el.textContent).not.toContain('consultant / agency');
  });

  it('2026-12-17: shows the unit\'s own fee, subsidy and contribution when paid milestone by milestone', async () => {
    await open(summary(), undefined, false, { certification: 'Silver', milestone: 1, schedule: 'EachMilestone', fee: 59000, payable: 11800, subsidyRate: '(80%)' });
    const box = el.querySelector('.hh-cost')!.textContent!;
    expect(box).toContain('Fee for milestone 1');
    expect(box).toContain('₹ 59,000');
    expect(box).toContain('80%');
    expect(box).toContain('₹ 11,800');
    expect(box).not.toContain('2,00,000');
    expect(el.querySelector('.hh-cost-note')!.textContent).toContain('You pay at the start of each milestone');
    expect(el.querySelector('.ph-sub')!.textContent!.trim()).toBe('Consultancy to help you reach your target level.');
  });

  it('2026-12-17: with "pay all at milestone 1" the box shows the fee for all three milestones, paid once', async () => {
    await open(summary(), undefined, false, { certification: 'Silver', milestone: 1, schedule: 'Once', fee: 265500, payable: 53100, subsidyRate: '(80%)' });
    const box = el.querySelector('.hh-cost')!.textContent!;
    expect(box).toContain('Handholding fee (milestones 1, 2 and 3)');
    expect(box).toContain('₹ 2,65,500');
    expect(box).toContain('₹ 53,100');
    expect(el.querySelector('.hh-cost-note')!.textContent).toContain('You pay once, at milestone 1, for all three milestones');
    expect(el.querySelector('.hh-cost-note')!.textContent).not.toContain('start of each milestone');
  });

  it('2026-12-17: milestones 2 and 3 already paid at milestone 1 say so', async () => {
    await open(summary(), undefined, false, { certification: 'Silver', milestone: 2, schedule: 'PaidAtMilestone1', fee: 0, payable: 0, subsidyRate: null });
    expect(el.querySelector('.hh-cost')!.textContent).toContain('Paid at milestone 1');
    expect(el.querySelector('.hh-cost')!.textContent).not.toContain('Your contribution');
  });

  it('shows no amounts when the fee cannot be read', async () => {
    await open();
    expect(el.querySelector('.hh-cost')!.textContent).toContain('Shown before you pay');
    expect(el.querySelector('.hh-cost')!.textContent).not.toContain('Fee for milestone');
    expect(el.querySelector('.hh-cost-note')!.textContent).toContain('shown on the payment page');
  });

  it('Apply on a level not started goes to the payment of its first milestone', async () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    await open();
    (card('Silver')!.querySelector('.hh-apply') as HTMLElement).click();
    expect(navigate).toHaveBeenCalledWith(['/msme/handholding', 'Silver', 'payment']);
  });

  it('shows the milestones of a level and sends APPLY to the payment of the milestone due', async () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    await open(summary({ SilverStatus: 2, SilverStatusOfNc: 1, SilverStatusOfNc1: 1, MilestoneCompletionStatus1: 100 }, [level('Silver', { milestonesStarted: 1, nextMilestone: 2 })]));

    // Started: no Apply on the card, "In progress" at the milestone due.
    expect(card('Silver')!.querySelector('.hh-apply')).toBeNull();
    expect(card('Silver')!.querySelector('.hh-chip')!.textContent).toContain('In progress · Milestone 2');
    expect(card('Silver')!.querySelector('.hh-track li.done .lbl')!.textContent).toBe('Baseline');
    expect(card('Silver')!.querySelector('.hh-track li.now .lbl')!.textContent).toBe('Review 1');

    expect(el.textContent).toContain('Baseline Diagnostic Study and Handholding Action Plan');
    expect(el.textContent).toContain('Implementation & Progress Review 1');

    const view = find('a', 'View action plan')!;
    expect(view.getAttribute('href')).toBe('/msme/certification/SilverMilestone1');
    // Milestone 2 can be paid (highlighted); milestone 3 not yet (no APPLY).
    const applies = milestoneApplies();
    expect(applies.map((b) => b.disabled)).toEqual([false]);
    const items = [...el.querySelectorAll('li.milestone')];
    expect(items[1].classList).toContain('is-now');
    expect(items[2].textContent).toContain('Starts after Milestone 2');
    applies[0].click();
    expect(navigate).toHaveBeenCalledWith(['/msme/handholding', 'Silver', 'payment']);
  });

  it('says Completed for a milestone the unit accepted (2026-11-16: it read "Applied")', async () => {
    await open(summary({ SilverStatus: 2, SilverStatusOfNc: 2, SilverStatusOfNc1: 1, SilverStatusOfNc2: 1, MilestoneCompletionStatus1: 100, MilestoneCompletionStatus2: 9 },
      [level('Silver', { milestonesStarted: 2, nextMilestone: 3, canPay: false })]));
    const items = [...el.querySelectorAll('li.milestone')].map((li) => li.textContent!);
    expect(items[0]).toContain('Completed');
    expect(items[0]).not.toContain('Applied');
    expect(items[1]).toContain('Applied');
  });

  it('2026-11-16: a Gold-certified unit takes ZED-X handholding (Silver and Gold disabled)', async () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    await open(summary(
      { EnableSilver: 0, EnableGold: 0, EnableZEDX: 1, CertifiedLevel: 'Gold', ZEDXStatus: 4, ZEDXStatusOfNc: 1, ZEDXStatusOfNc1: 1, MilestoneCompletionStatusZEDX1: 100 },
      [level('Silver', { enabled: false, canPay: false, lockCode: 'certified' }), level('Gold', { enabled: false, canPay: false, lockCode: 'certified' }), level('ZEDX', { milestonesStarted: 1, nextMilestone: 2 })]));
    expect(cards().filter((c) => !c.classList.contains('is-locked')).map((c) => c.dataset['level'])).toEqual(['ZEDX']);
    expect(card('Silver')!.querySelector('[data-locked]')!.textContent).toContain('Not needed: your unit is already Gold certified.');
    expect(card('ZEDX')!.querySelector('.hh-name')!.textContent).toBe('ZED-X');
    expect(card('ZEDX')!.classList).toContain('hh-zedx');
    expect(card('ZEDX')!.querySelector('.hh-badge img')!.getAttribute('src')).toBe('/Images/Dashboard/zedx.svg');

    expect(msTitle()).toBe('ZED-X handholding: milestones');
    expect(el.textContent).toContain('Baseline Diagnostic Study and Handholding Action Plan'); // 2026-12-16: one name for every level
    expect(el.textContent).not.toContain('Basic diagnostic study');
    expect(find('a', 'View action plan')!.getAttribute('href')).toBe('/msme/certification/ZEDXMilestone1');
    milestoneApplies()[0].click();
    expect(navigate).toHaveBeenCalledWith(['/msme/handholding', 'ZEDX', 'payment']);
  });

  it('opens the milestones of the level in ?level= (BACK of the payment page)', async () => {
    await open(summary({ EnableGold: 1 }, [level('Silver'), level('Gold')]), 'gold');
    expect(msTitle()).toBe('Gold handholding: milestones');
    expect(card('Gold')!.classList).toContain('is-active');
    expect(card('Silver')!.classList).not.toContain('is-active');
  });

  it('ignores ?level= for a disabled level', async () => {
    await open(summary(), 'Gold');
    expect(card('Gold')!.classList).toContain('is-locked');
    expect(msTitle()).toBe('Silver handholding: milestones');
  });

  it('keeps a disabled level the unit already started (paid or in progress) and switches levels from the cards', async () => {
    await open(summary({ EnableSilver: 0, EnableGold: 1, SilverStatus: 2 }, [level('Silver', { enabled: false, canPay: false }), level('Gold')]));
    expect(cards().filter((c) => !c.classList.contains('is-locked')).map((c) => c.dataset['level'])).toEqual(['Silver', 'Gold']);
    (card('Gold')!.querySelector('.hh-pick') as HTMLElement).click();
    await settled();
    expect(msTitle()).toBe('Gold handholding: milestones');
    expect(card('Gold')!.querySelector('.hh-viewing')).toBeNull(); // Gold keeps its Apply
    expect(card('Gold')!.classList).toContain('is-active');
  });

  it('2026-12-29: says that the certificate is suspended, withdrawn or expired; a started level goes on', async () => {
    const closed = (code: string) => level('Gold', { enabled: false, canPay: false, lockCode: code, lockWith: 'Bronze' });
    await open(summary({ EnableSilver: 1, EnableGold: 0, CertifiedLevel: 'Bronze', SilverStatus: 4, SilverStatusOfNc: 1, SilverStatusOfNc1: 1, MilestoneCompletionStatus1: 100 },
      [level('Silver', { milestonesStarted: 1, nextMilestone: 2 }), closed('suspended'), level('ZEDX', { enabled: false, canPay: false, lockCode: 'expired', lockWith: 'Bronze' })]));
    expect(card('Silver')!.classList).not.toContain('is-locked');
    expect(card('Gold')!.querySelector('[data-locked]')!.textContent).toContain('Your Bronze certificate is suspended. Handholding opens again once the certificate is active.');
    expect(card('ZEDX')!.querySelector('[data-locked]')!.textContent).toContain('Your Bronze certificate has expired. Handholding opens again once your unit is certified again.');
  });

  it('2026-12-16: a ZED-X-certified unit sees every level disabled, no milestones or cost', async () => {
    await open(summary({ EnableSilver: 0, EnableGold: 0, EnableZEDX: 0, CertifiedLevel: 'ZEDX' },
      [level('Silver', { enabled: false, canPay: false, lockCode: 'certified' }), level('Gold', { enabled: false, canPay: false, lockCode: 'certified' }), level('ZEDX', { enabled: false, canPay: false, lockCode: 'certified' })]));
    expect(cards().filter((c) => c.classList.contains('is-locked')).length).toBe(3);
    expect(card('ZEDX')!.querySelector('[data-locked]')!.textContent).toContain('Not needed: your unit is already ZED-X certified.');
    expect(el.querySelector('#hh-milestones')).toBeNull();
    expect(el.textContent).not.toContain('Cost and subsidy');
  });

  it('2026-12-16: no next level while a handholding is unfinished, even when a new certificate makes it due', async () => {
    // The user's case: Bronze, Silver handholding at milestone 1 accepted only, Silver certified meanwhile.
    await open(summary({ EnableSilver: 0, EnableGold: 0, CertifiedLevel: 'Silver', SilverStatus: 4, SilverStatusOfNc: 1, SilverStatusOfNc1: 1, MilestoneCompletionStatus1: 100 },
      [level('Silver', { enabled: false, canPay: false, milestonesStarted: 1, nextMilestone: 2 }), level('Gold', { enabled: false, canPay: false, lockCode: 'busy', lockWith: 'Silver' }), level('ZEDX', { enabled: false, canPay: false, lockCode: 'zedx' })]));
    expect(card('Silver')!.classList).not.toContain('is-locked');
    expect(card('Silver')!.classList).toContain('is-active');
    expect(card('Gold')!.querySelector('[data-locked]')!.textContent).toContain('Opens when your Silver handholding is complete.');
    expect(card('ZEDX')!.querySelector('[data-locked]')!.textContent).toContain('Opens when your unit is ZED Gold certified.');
  });

  it('2026-12-17: one handholding per certified level; a level taken again lists its earlier round\'s reports', async () => {
    await open(summary({ EnableSilver: 1, EnableGold: 0, CertifiedLevel: 'Bronze', SilverStatus: 2, SilverStatusOfNc: 1 },
      [level('Silver', { milestonesStarted: 1, nextMilestone: 2, canPay: false }), level('Gold', { enabled: false, canPay: false, lockCode: 'taken', lockWith: 'Silver', lockOpensAt: 'Silver' }),
        level('ZEDX', { enabled: false, canPay: false, lockCode: 'zedx' })]));
    expect(card('Gold')!.querySelector('[data-locked]')!.textContent).toContain(
      'Handholding is taken once at each certification level: Silver handholding is taken at Bronze level. Gold handholding opens when your unit is ZED Silver certified.');
  });

  it('2026-12-17: Gold open again at Silver shows the earlier Gold round with its milestone reports', async () => {
    await open(summary({ EnableSilver: 0, EnableGold: 1, CertifiedLevel: 'Silver' },
      [level('Silver', { enabled: false, canPay: false, lockCode: 'certified' }), level('Gold', { earlierRounds: 1 }), level('ZEDX', { enabled: false, canPay: false, lockCode: 'zedx' })]));
    expect(card('Silver')!.querySelector('[data-locked]')!.textContent).toContain('Not needed: your unit is already Silver certified.');
    expect(msTitle()).toBe('Gold handholding: milestones');
    const earlier = el.querySelector('[data-earlier-rounds]')!;
    expect(earlier.textContent).toContain('Gold handholding, round 1');
    expect([...earlier.querySelectorAll('a')].map((a) => a.getAttribute('href'))).toEqual([
      '/msme/report/milestone/Gold?milestone=1&round=1',
      '/msme/report/milestone/Gold?milestone=2&round=1',
      '/msme/report/milestone/Gold?milestone=3&round=1',
    ]);
  });

  it('2026-12-17: an earlier round has its case study when Admin lets units open case studies', async () => {
    await open(summary({ EnableSilver: 0, EnableGold: 1, CertifiedLevel: 'Silver' },
      [level('Silver', { enabled: false, canPay: false, lockCode: 'certified' }), level('Gold', { earlierRounds: 1 }), level('ZEDX', { enabled: false, canPay: false, lockCode: 'zedx' })]),
      undefined, true);
    const study = el.querySelector('[data-earlier-rounds] [data-earlier-case-study]') as HTMLAnchorElement;
    expect(study.getAttribute('href')).toBe('/msme/report/case-study/Gold?round=1');
    expect(study.target).toBe('_blank');
  });

  it('2026-12-16: a level finished earlier stays open for its reports and final report', async () => {
    await open(summary({ EnableSilver: 0, EnableGold: 1, CertifiedLevel: 'Silver', SilverStatus: 4, SilverStatusOfNc: 3, SilverStatusOfNc1: 1, SilverStatusOfNc2: 1, SilverStatusOfNc3: 1,
      MilestoneCompletionStatus1: 100, MilestoneCompletionStatus2: 100, MilestoneCompletionStatus3: 100 },
      [level('Silver', { enabled: false, canPay: false, milestonesStarted: 3, nextMilestone: 3 }), level('Gold')]), undefined, true);
    expect(msTitle()).toBe('Gold handholding: milestones'); // the level it can take now first
    (card('Silver')!.querySelector('.hh-pick') as HTMLElement).click();
    await settled();
    expect(msTitle()).toBe('Silver handholding: milestones');
    expect(find('a', 'View action plan')!.getAttribute('href')).toBe('/msme/certification/SilverMilestone1');
    expect([...el.querySelectorAll('a')].filter((a) => a.textContent!.trim() === 'View report').map((a) => a.getAttribute('href')))
      .toEqual(['/msme/certification/SilverMilestone2', '/msme/certification/SilverMilestone3']);
    expect(el.querySelector('[data-final-report]')!.getAttribute('href')).toBe('/msme/certification/SilverMilestone3');
    // 2026-12-17: and its case study, in a new tab.
    const study = el.querySelector('[data-case-study]') as HTMLAnchorElement;
    expect(study.getAttribute('href')).toBe('msme/report/case-study/Silver');
    expect(study.target).toBe('_blank');
  });

  it('2026-12-16: a click on the tracker or anywhere on an open card shows its milestones; a locked card does nothing', async () => {
    await open(summary({ EnableSilver: 1, EnableGold: 1 }, [level('Silver'), level('Gold')]));
    expect(msTitle()).toBe('Silver handholding: milestones');
    (card('Gold')!.querySelector('.hh-track') as HTMLElement).click();
    await settled();
    expect(msTitle()).toBe('Gold handholding: milestones');
    (card('Silver')!.querySelector('.hh-chip') as HTMLElement).click();
    await settled();
    expect(msTitle()).toBe('Silver handholding: milestones');
    card('ZEDX')!.click();
    await settled();
    expect(msTitle()).toBe('Silver handholding: milestones');
  });

  it('2026-12-16: milestones not open yet show their button disabled, like Milestone 1', async () => {
    await open();
    expect(milestoneApplies().length).toBe(1);
    const waiting = [...el.querySelectorAll('[data-ms-wait]')] as HTMLButtonElement[];
    expect(waiting.map((b) => b.textContent!.trim())).toEqual(['Apply', 'Apply', 'View final report']);
    expect(waiting.every((b) => b.disabled)).toBe(true);
  });

  it('shows the details pop-up for an unpaid level and the information pop-ups', async () => {
    await open();
    find('button', 'View details')!.click();
    await settled();
    expect(el.textContent).toContain('Click on APPLY button to start Application Process');
    (el.querySelector('.modal [aria-label="Close"]') as HTMLElement).click();
    await settled();

    (el.querySelector('[aria-label="About Handholding for Silver Level"]') as HTMLElement).click();
    await settled();
    expect(el.querySelector('.modal [data-key="msme.handholding.info.level"]')).not.toBeNull();
    (el.querySelector('.modal [aria-label="Close"]') as HTMLElement).click();
    await settled();

    (el.querySelector('[aria-label="About Handholding Support"]') as HTMLElement).click();
    await settled();
    expect(el.querySelector('.modal [data-key="msme.handholding.info.general"]')).not.toBeNull();
  });

  const openInfo = async (label: string) => {
    (el.querySelector(`[aria-label="${label}"]`) as HTMLElement).click();
    await settled();
  };
  const infoFigures = () => el.querySelector('[data-info-cost]')?.textContent?.replace(/\s+/g, ' ').trim();

  /** 2026-12-23 (the user's approved pop-up): badge, status, the Admin's points, the unit's own figures, Close and Apply. */
  it('shows a level\'s status, the unit\'s own figures and Apply in the information pop-up', async () => {
    await open(summary(), undefined, false, { certification: 'Silver', milestone: 1, schedule: 'EachMilestone', fee: 59000, payable: 11800, subsidyRate: '(80%)' });
    await openInfo('About Handholding for Silver Level');
    expect(el.querySelector('#infoTitle')!.textContent).toBe('Handholding for Silver Level');
    expect((el.querySelector('.hi-badge') as HTMLImageElement).getAttribute('src')).toContain('silver');
    expect(el.querySelector('.hi-chip')!.textContent).toBe('Not started');
    expect(infoFigures()).toContain('Your subsidy (Micro)80%');
    expect(infoFigures()).toContain('You pay for milestone 1₹ 11,800');
    const go = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    (el.querySelector('[data-info-apply]') as HTMLElement).click();
    await settled();
    expect(go).toHaveBeenCalledWith(['/msme/handholding', 'Silver', 'payment']);
    expect(el.querySelector('.modal')).toBeNull();
  });

  it('asks for the fee of a level that is not the selected one when its information opens; one payment for all milestones says so', async () => {
    await open(summary({ EnableGold: 1 }, [level('Silver'), level('Gold'), level('ZEDX', { enabled: false, canPay: false, lockCode: 'zedx' })]));
    await openInfo('About Handholding for Gold Level');
    expect(infoFigures()).toBeUndefined();
    http.expectOne('/api/msme/consultancy-payments/Gold/cost').flush({ certification: 'Gold', milestone: 1, schedule: 'Once', fee: 177000, payable: 0, subsidyRate: '(100%)' });
    await settled();
    expect(infoFigures()).toContain('You pay for milestones 1, 2 and 3₹ 0');
  });

  it('says why a locked level is closed, with no figures and no Apply; the general information leads to My Documents', async () => {
    await open();
    await openInfo('About Handholding for ZED-X Level');
    expect(el.querySelector('.hi-chip')!.textContent).toBe('Locked');
    expect(el.querySelector('[data-info-locked]')!.textContent).toContain('Opens when your unit is ZED Gold certified.');
    expect(infoFigures()).toBeUndefined();
    expect(el.querySelector('[data-info-apply]')).toBeNull();
    expect(costRequests()).toEqual([]);
    (find('.modal-footer button', 'Close') as HTMLElement).click();
    await settled();
    expect(el.querySelector('.modal')).toBeNull();

    await openInfo('About Handholding Support');
    expect(el.querySelector('#infoTitle')!.textContent).toBe('Handholding Support');
    expect(find('.modal a', 'My Documents')!.getAttribute('href')).toBe('/msme/documents');
  });

  /** 2026-12-16 (the user): Accept and Reject of a milestone waiting for the unit each open the OTP screen. */
  it('offers Accept and Reject for a milestone waiting for the unit, each opening the OTP screen', async () => {
    await open(
      summary({ SilverStatus: 9, SilverStatusOfNc: 1, SilverStatusOfNc1: 1, MilestoneCompletionStatus1: 16 }, [
        level('Silver', { milestonesStarted: 1, nextMilestone: 2, canPay: false, refusal: 'Milestone 1 must be completed and accepted before Milestone 2 can be paid.', awaitingAcceptance: 1 }),
      ]),
    );
    expect(el.textContent).toContain('Milestone 1 must be completed and accepted');
    expect(el.querySelector('li.milestone')!.textContent).toContain('Submitted by the consultant: please accept');
    expect(find('a', 'Accept milestone 1')!.getAttribute('href')).toBe('/msme/handholding/Silver/milestone/1/accept');
    const reject = find('a', 'Reject milestone 1')!;
    expect(reject.getAttribute('href')).toBe('/msme/handholding/Silver/milestone/1/reject');
    expect(reject.className).toContain('btn-danger');
    expect(el.querySelector('.modal')).toBeNull();
    http.expectNone(`${API}/accept-milestone`);
  });

  it('shows the API error', async () => {
    fixture = TestBed.createComponent(HandholdingPage);
    el = fixture.nativeElement;
    await settled();
    http.expectOne(API).flush({ title: 'Handholding Support details are not available for this unit.' }, { status: 404, statusText: 'Not Found' });
    await settled();
    expect(el.textContent).toContain('Handholding Support details are not available for this unit.');
  });
});
