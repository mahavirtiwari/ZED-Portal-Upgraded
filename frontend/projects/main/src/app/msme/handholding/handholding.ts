import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import {
  HANDHOLDING_LEVELS,
  HandholdingApi,
  HandholdingCost,
  HandholdingLevel,
  HandholdingSummary,
  LevelState,
  MILESTONE_NUMBERS,
  Row,
  completionColumn,
  handholdingLevel,
  handholdingMilestoneName,
  handholdingLevelName,
} from './handholding.api';
import { HandholdingLevelCard, LevelCardVm } from './handholding-level-card';
import { HandholdingInfo } from './handholding-info';
import { PageHead } from '../shared/page-head';
import { TextPipe, t } from '../../content/page-text';
import { InrPipe } from '../../inr-number';
import { msmeCaseStudyAvailableUrl } from '../../case-study/case-study.api';

type InfoTopic = 'My' | HandholdingLevel;

/** One milestone row of the level view. */
interface MilestoneRow {
  number: number;
  /** The milestone's name without its "Milestone n:" prefix. */
  title: string;
  /** Greyed out until the previous milestone is accepted (status 100). */
  disabled: boolean;
  /** Payment made (StatusOfNc{n} = 1): VIEW opens the certification page of the milestone. */
  applied: boolean;
  /** APPLY leads to the payment; only for the milestone the server says can be paid now. */
  canApply: boolean;
  /** "ACCEPT MILESTONE n": the consultant has submitted it (status 16). */
  canAccept: boolean;
  /** 2026-11-16: accepted by the MSME (status 100): "Completed", not "Applied". */
  accepted: boolean;
  /** The milestone being worked on now (highlighted). */
  now: boolean;
  /** Its state, top right ("Completed", "Starts after Milestone 1", ...). */
  state: string;
}

/**
 * Handholding Support of the signed-in MSME. Port of Frontend/Msme/HandholdingSupport.cshtml (step 1:
 * level cards, milestones, accept milestone, information pop-ups). The disclaimer, instructions and
 * payment steps of that page are {@link ConsultancyPaymentPage} (/msme/handholding/:level/payment);
 * the milestone details are the certification page (/msme/certification/SilverMilestone1, ...).
 * 2026-11-17 (the user's design): one card per level open to the unit with a four-point tracker; the selected level
 * (outlined) shows its milestones below on the same page; the cost and subsidy in the right column.
 */
/** caseStudies' entry for the earlier rounds' case studies (2026-12-17). */
const EARLIER_CASE_STUDIES = '*earlier';

@Component({
  selector: 'zed-msme-handholding',
  imports: [RouterLink, DatePipe, ContentTextComponent, PageHead, HandholdingLevelCard, HandholdingInfo, TextPipe, InrPipe],
  templateUrl: './handholding.html',
  styleUrls: ['../shared/msme-page.scss', './handholding.scss'],
})
export class HandholdingPage {
  private readonly api = inject(HandholdingApi);
  private readonly router = inject(Router);

  /** `?level=Silver`: open that level's milestones (the BACK of the payment page, as the old DisplayStep = 1). */
  readonly levelParam = input('', { alias: 'level' });

  protected readonly levels = HANDHOLDING_LEVELS;

  /**
   * 2026-11-17 (the user): only the levels open to the unit (Bronze: Silver or Gold; Silver: Gold; Gold: ZED-X; the
   * server's Enable{Level}), and a level it has already paid for or started, so that work in progress stays shown.
   */
  protected readonly shownLevels = computed(() => {
    if (!this.data()) return [];
    // 2026-12-16 (the user: "do not remove any certification label in handholding. Only disable it as per the rule"):
    // Silver, Gold and ZED-X are always shown; a level not open by the rule and never taken is disabled with its reason.
    return [...this.levels];
  });

  /** Disabled: not open to the unit by the rule and never taken (a level taken earlier stays usable for its data). */
  protected locked(level: HandholdingLevel): boolean {
    return this.cardDisabled(level) && !this.started(level) && this.num(`${level}Status`) === 0;
  }

  /**
   * Why a disabled level is not open: the server's reason (HandholdingEligibility.LockCodes; 2026-12-17, the user: "at any
   * certification level, only handholding will be taken once"), worded here so the Admin can edit it (Texts).
   */
  private lockReason(level: HandholdingLevel): string {
    const state = this.state(level);
    const certified = String(this.status()['CertifiedLevel'] ?? '').trim();
    const name = (l: string | null | undefined) => (l === 'ZEDX' ? 'ZED-X' : (l ?? ''));
    switch (state?.lockCode) {
      case 'certified':
        return t('msme.handholding.levelCard.locked.certified', 'Not needed: your unit is already {level} certified.', { level: name(certified) });
      case 'zedx':
        return t('msme.handholding.levelCard.locked.zedx', 'Opens when your unit is ZED Gold certified.');
      case 'closed':
        return t('msme.handholding.levelCard.locked.closed', 'This level is not open for applications at present.');
      // 2026-12-29 (the user: "For uptake of handholding, existing certificate active must be there").
      case 'suspended':
        return t('msme.handholding.levelCard.locked.suspended', 'Your {level} certificate is suspended. Handholding opens again once the certificate is active.', { level: name(state.lockWith) });
      case 'withdrawn':
        return t('msme.handholding.levelCard.locked.withdrawn', 'Your {level} certificate has been withdrawn. Handholding opens again once your unit is certified again.', { level: name(state.lockWith) });
      case 'expired':
        return t('msme.handholding.levelCard.locked.expired', 'Your {level} certificate has expired. Handholding opens again once your unit is certified again.', { level: name(state.lockWith) });
      case 'busy':
        return t('msme.handholding.levelCard.locked.busy', 'Opens when your {level} handholding is complete.', { level: name(state.lockWith) });
      case 'taken':
        return state.lockOpensAt
          ? t(
              'msme.handholding.levelCard.locked.takenOpens',
              'Handholding is taken once at each certification level: {taken} handholding is taken at {certified} level. {level} handholding opens when your unit is ZED {opensAt} certified.',
              { taken: name(state.lockWith), certified: name(certified), level: name(level), opensAt: name(state.lockOpensAt) },
            )
          : t('msme.handholding.levelCard.locked.taken', 'Handholding is taken once at each certification level: {taken} handholding is taken at {certified} level.', {
              taken: name(state.lockWith),
              certified: name(certified),
            });
      default:
        return t('msme.handholding.levelCard.locked.bronze', 'Opens when your unit is ZED Bronze certified.');
    }
  }
  protected readonly levelName = handholdingLevelName;

  /** The level's picture (ZED-X has an SVG). */
  protected logo(level: HandholdingLevel): string {
    return level === 'ZEDX' ? '/Images/Dashboard/zedx.svg' : `/Images/Dashboard/${level.toLowerCase()}.png`;
  }
  private readonly http = inject(HttpClient);
  protected readonly data = signal<HandholdingSummary | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  /** 2026-11-21: what the last acceptance did (e.g. the next milestone started, paid with milestone 1). */
  protected readonly notice = signal('');
  protected readonly loadedAt = signal(new Date());

  /** Level whose milestones are shown below the cards (outlined). */
  protected readonly selected = signal<HandholdingLevel | null>(null);
  protected readonly crumbs = computed(() => [
    { label: t('msme.handholding.crumb.home', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.handholding.crumb.incentives', 'Incentives'), link: '/msme/dashboard', fragment: 'incentives' },
    { label: t('msme.handholding.crumb.handholding', 'Handholding support') },
  ]);
  protected readonly info = signal<InfoTopic | null>(null);
  protected readonly detailsOf = signal<HandholdingLevel | null>(null);
  private preselected = false;

  protected readonly msme = computed<Row>(() => this.data()?.msme ?? {});
  protected readonly status = computed<Row>(() => this.data()?.status ?? {});

  /**
   * 2026-12-17 (handholding test: the box showed Rs. 2,00,000 from the information text and "You pay at the start of each
   * milestone" also when the Admin's schedule is "pay all at milestone 1"): the unit's own fee for the selected level.
   */
  private readonly costs = signal<Partial<Record<HandholdingLevel, HandholdingCost | null>>>({});
  protected readonly cost = computed(() => {
    const level = this.selected();
    return level ? this.costs()[level] ?? null : null;
  });
  private readonly loadCost = effect(() => {
    const level = this.selected();
    this.data();
    if (level) void this.fetchCost(level);
  });

  private async fetchCost(level: HandholdingLevel): Promise<void> {
    let cost: HandholdingCost | null = null;
    try {
      cost = (await firstValueFrom(this.api.cost(level))) ?? null;
    } catch {
      // No amounts: the payment page shows them.
    }
    this.costs.update((c) => ({ ...c, [level]: cost }));
  }

  /** The level card the information pop-up is about (null: the general information), and that level's own fee. */
  protected readonly infoCard = computed(() => this.cards().find((c) => c.code === this.info()) ?? null);
  protected readonly infoCost = computed(() => {
    const topic = this.info();
    return topic && topic !== 'My' ? this.costs()[topic] ?? null : null;
  });

  /** An "i" button: the fee of a level that is not the selected one is asked for now (a locked level has none). */
  protected openInfo(topic: InfoTopic): void {
    this.info.set(topic);
    if (topic !== 'My' && topic !== this.selected() && !this.locked(topic)) void this.fetchCost(topic);
  }

  /** Apply in the information pop-up: as Apply on the level's card. */
  protected applyFromInfo(): void {
    const card = this.infoCard();
    this.info.set(null);
    if (card) this.applyLevel(card);
  }

  /** The subsidy rate without its brackets ("(80%)" → "80%"). */
  protected subsidyRate(c: HandholdingCost): string {
    return (c.subsidyRate ?? '').replace(/[()]/g, '').trim();
  }

  /** The unit's size (Micro / Small / Medium): the subsidy depends on it. */
  protected readonly size = computed(() => {
    const s = String(this.msme()['EnterpriseType'] ?? '').trim();
    return /^(micro|small|medium)$/i.test(s) ? s.charAt(0).toUpperCase() + s.slice(1).toLowerCase() : '';
  });

  protected readonly subtitle = computed(() => t('msme.handholding.sub', 'Consultancy to help you reach your target level.'));

  protected readonly cards = computed<LevelCardVm[]>(() =>
    this.shownLevels().map((level) => {
      const started = this.started(level);
      const completed = this.completed(level);
      const current = this.currentMilestone(level);
      const labels = [t('msme.handholding.levelCard.step.baseline', 'Baseline'), t('msme.handholding.levelCard.step.review1', 'Review 1'), t('msme.handholding.levelCard.step.review2', 'Review 2')];
      const points = labels.map((label, i) => ({
        label,
        done: completed || this.isAccepted(level, i + 1),
        now: started && !completed && current === i + 1,
      }));
      return {
        code: level,
        name: handholdingLevelName(level),
        logo: this.logo(level),
        chip: completed
          ? { label: t('msme.handholding.levelCard.chip.completed', 'Completed'), tone: 'done' as const }
          : started
            ? { label: t('msme.handholding.levelCard.chip.inProgress', 'In progress · Milestone {number}', { number: current }), tone: 'prog' as const }
            : { label: t('msme.handholding.levelCard.chip.notStarted', 'Not started'), tone: 'new' as const },
        points: [...points, { label: t('msme.handholding.levelCard.step.complete', 'Complete'), done: completed, now: false }],
        canApply: !started && !!this.state(level)?.canPay,
        selected: this.selected() === level,
        lockedNote: this.locked(level) ? this.lockReason(level) : null,
      };
    }),
  );

  protected readonly milestones = computed<MilestoneRow[]>(() => {
    const level = this.selected();
    if (!level) return [];
    const state = this.state(level);
    let nowTaken = false;
    return MILESTONE_NUMBERS.map((n) => {
      const row = {
        number: n,
        title: handholdingMilestoneName(n) ?? '',
        disabled: n > 1 && this.num(completionColumn(level, n - 1)) < 100,
        applied: this.num(`${level}StatusOfNc${n}`) === 1,
        canApply: !!state?.canPay && state.nextMilestone === n,
        canAccept: this.num(completionColumn(level, n)) === 16,
        accepted: this.num(completionColumn(level, n)) >= 100,
        now: false,
        state: '',
      };
      row.state = row.canAccept
        ? t('msme.handholding.milestones.state.submitted', 'Submitted by the consultant: please accept')
        : row.accepted
          ? t('msme.handholding.milestones.state.completed', 'Completed')
          : row.applied
            ? t('msme.handholding.milestones.state.applied', 'Applied · in progress')
            : row.canApply
              ? t('msme.handholding.milestones.state.apply', 'Apply and pay to start')
              : row.disabled
                ? t('msme.handholding.milestones.state.waiting', 'Starts after Milestone {number}', { number: n - 1 })
                : t('msme.handholding.milestones.state.notStarted', 'Not started');
      if (!nowTaken && !row.accepted && (row.canAccept || row.applied || row.canApply)) row.now = nowTaken = true;
      return row;
    });
  });

  constructor() {
    void this.load();
  }

  /** 2026-12-17: the levels whose handholding case study the unit may open now (after accepting Milestone 3). */
  protected readonly caseStudies = signal<ReadonlySet<string>>(new Set());

  protected async load(): Promise<void> {
    const d = await this.call(this.api.get());
    if (d) {
      this.data.set(d);
      this.loadedAt.set(new Date());
      this.preselect();
      void this.loadCaseStudies();
    }
  }

  /** Asks, for each finished level, whether its case study opens (Admin → Case Study Settings may keep it from units). */
  private async loadCaseStudies(): Promise<void> {
    const done = this.cards().filter((c) => c.chip.tone === 'done').map((c) => c.code);
    const open = new Set<string>();
    for (const level of done) {
      try {
        const r = await firstValueFrom(this.http.get<{ available: boolean }>(msmeCaseStudyAvailableUrl(level)));
        if (r?.available) open.add(level);
      } catch {
        // No button: the case study is optional.
      }
    }
    // Earlier rounds are kept aside only once accepted at Milestone 3: one answer covers them all (Admin lets units open it).
    const earlier = this.levels.find((l) => (this.state(l)?.earlierRounds ?? 0) > 0);
    if (earlier) {
      try {
        const r = await firstValueFrom(this.http.get<{ available: boolean }>(msmeCaseStudyAvailableUrl(earlier, 1)));
        if (r?.available) open.add(EARLIER_CASE_STUDIES);
      } catch {
        // No links: the case study is optional.
      }
    }
    this.caseStudies.set(open);
  }

  protected readonly earlierCaseStudies = computed(() => this.caseStudies().has(EARLIER_CASE_STUDIES));

  /**
   * The level whose milestones open below: once, the level of the query parameter if it is shown; otherwise (and when
   * the selected level is no longer shown) the level in progress, else the first level shown.
   */
  private preselect(): void {
    const shown = this.shownLevels();
    if (!this.preselected) {
      this.preselected = true;
      const level = handholdingLevel(this.levelParam());
      if (level && shown.includes(level) && !this.locked(level)) {
        this.selected.set(level);
        return;
      }
    }
    const current = this.selected();
    if (current && shown.includes(current) && !this.locked(current)) return;
    const busy = shown.filter((l) => this.started(l));
    // In progress first, then a level the unit can take now, then one it finished earlier (its milestones and reports).
    this.selected.set(busy.find((l) => !this.completed(l)) ?? shown.find((l) => !this.locked(l) && !this.started(l)) ?? busy[0] ?? null);
  }

  /** 2026-12-17: the earlier rounds of a level the unit took again (newest first), whose reports stay readable. */
  protected earlierRounds(state: LevelState): number[] {
    const n = Math.min(state.earlierRounds ?? 0, 99);
    return Array.from({ length: n }, (_, i) => n - i);
  }

  protected state(level: HandholdingLevel): LevelState | undefined {
    return this.data()?.levels.find((l) => l.certification === level);
  }

  protected num(field: string): number {
    return Number(this.status()[field] ?? 0) || 0;
  }

  protected paid(level: HandholdingLevel): boolean {
    return Number(this.msme()[`Is${level}PaymentDone`] ?? 0) === 1;
  }

  protected cardDisabled(level: HandholdingLevel): boolean {
    return this.num(`Enable${level}`) === 0;
  }

  /** Paid for, or a milestone started. */
  private started(level: HandholdingLevel): boolean {
    return this.paid(level) || this.num(`${level}StatusOfNc`) > 0;
  }

  private isAccepted(level: HandholdingLevel, milestone: number): boolean {
    return this.num(completionColumn(level, milestone)) >= 100;
  }

  /** All three milestones accepted (or the old page's "Completed": the third milestone started and status 4). */
  private completed(level: HandholdingLevel): boolean {
    return [1, 2, 3].every((n) => this.isAccepted(level, n)) || (this.num(`${level}StatusOfNc`) === 3 && this.num(`${level}Status`) === 4);
  }

  /** The first milestone not accepted yet (1–3). */
  private currentMilestone(level: HandholdingLevel): number {
    return [1, 2, 3].find((n) => !this.isAccepted(level, n)) ?? 3;
  }

  /** A level card: show its milestones below. */
  protected openLevel(level: HandholdingLevel): void {
    if (!this.shownLevels().includes(level) || this.locked(level)) return;
    this.selected.set(level);
    if (window.innerWidth < 992) document.getElementById('hh-milestones')?.scrollIntoView?.({ behavior: 'smooth', block: 'start' });
  }

  /** "View details" of the selected level: its milestones when paid, the details pop-up otherwise. */
  protected viewDetails(level: HandholdingLevel): void {
    if (this.paid(level)) this.openLevel(level);
    else this.detailsOf.set(level);
  }

  /** Apply of a level card (not started, payable): the disclaimer, instructions and payment of its first milestone. */
  protected applyLevel(card: LevelCardVm): void {
    if (!card.canApply) return;
    void this.router.navigate(['/msme/handholding', card.code, 'payment']);
  }

  protected apply(m: MilestoneRow): void {
    const level = this.selected();
    if (!level || !m.canApply) return;
    void this.router.navigate(['/msme/handholding', level, 'payment']);
  }

  protected milestoneRoute(m: MilestoneRow): string {
    return `/msme/certification/${this.selected()}Milestone${m.number}`;
  }

  /** 2026-12-16: the OTP screen to accept or reject the milestone waiting for the unit. */
  protected decisionRoute(m: MilestoneRow, action: 'accept' | 'reject'): string {
    return `/msme/handholding/${this.selected()}/milestone/${m.number}/${action}`;
  }

  private async call<T>(req: Observable<T>): Promise<T | null> {
    this.busy.set(true);
    this.error.set('');
    try {
      return await firstValueFrom(req);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
      window.scrollTo({ top: 0, behavior: 'smooth' });
      return null;
    } finally {
      this.busy.set(false);
    }
  }
}
