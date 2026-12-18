import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { Row, SiteAssessmentApi, SiteAssessmentData, SitePhoto, SiteRequirement, SiteSection, canonicalSiteAssessment } from './site-assessment.api';
import { TextPipe, t } from '../../content/page-text';
import { Crumb, PageHead } from '../shared/page-head';
import { UnitFacts } from '../shared/unit-facts';
import { levelName } from '../shared/levels';
import { RequirementVideo } from '../shared/requirement-video';
import { ParameterNav } from '../shared/parameter-status';
import { paramNo } from '../shared/parameter-number';
import { CaseChip, CaseHeader } from '../../staff/case-overview/case-overview';
import { UNIT_VIEW_STYLES } from '../../staff/assessment/da-details.layout';
import { MilestoneBasicInfo } from '../../staff/consultancy/milestones/milestone-basic-info';
import { MilestoneSiteTour } from '../../staff/consultancy/milestones/milestone-site-tour';
import type { MilestonePhoto } from '../../staff/consultancy/milestones/milestones.api';
import { DashIcon } from '../dashboard/dash-icon';

export type SiteTab = 'basic' | 'tour' | 'parameters';

/**
 * Read-only report of the MSME's site (onsite/remote) assessment for Silver/Gold, or of a
 * handholding milestone. Port of Views/Msme/SiteAssessmentInfo.cshtml (MSME view). The assessor and
 * agency controls of the old page (validate, edit remarks, final submit, photo capture) are not part
 * of it; Bootstrap tabs and the image modal are signal-controlled markup.
 */
@Component({
  selector: 'zed-msme-site-assessment',
  imports: [RouterLink, NgTemplateOutlet, PageHead, UnitFacts, RequirementVideo, TextPipe, CaseHeader, DashIcon, MilestoneBasicInfo, MilestoneSiteTour],
  // 2026-12-18 (the user: "make it similar to the logins design"): a handholding milestone has the staff milestone page's tab bar
  // and cards (UNIT_VIEW_STYLES).
  styles: [UNIT_VIEW_STYLES],
  templateUrl: './site-assessment.html',
  styleUrls: ['../shared/msme-page.scss', './site-assessment.scss'],
  host: { '(document:keydown.escape)': 'closePreview()' },
})
export class SiteAssessmentPage {
  /** Route parameter :certification. */
  readonly certification = input.required<string>();

  private readonly api = inject(SiteAssessmentApi);
  private request = 0;

  protected readonly data = signal<SiteAssessmentData | null>(null);
  protected readonly loading = signal(false);
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  protected readonly error = signal('');
  protected readonly tab = signal<SiteTab>('basic');
  /** Address of the image shown in the "Image" pop-up. */
  protected readonly preview = signal<string | null>(null);

  protected readonly type = computed(() => canonicalSiteAssessment(this.certification()));
  protected readonly msme = computed<Row>(() => this.data()?.msme ?? {});
  protected readonly basic = computed<Row>(() => this.data()?.basicInfo ?? {});
  protected readonly assessment = computed<Row>(() => this.data()?.assessment ?? {});
  protected readonly isMilestone = computed(() => this.data()?.kind === 'milestone');
  /** 2026-11-14: "Gold", "Gold surveillance" or "Silver milestone 2", for the header and the facts strip. */
  protected readonly levelTitle = computed(() => {
    const c = this.type() ?? this.certification() ?? '';
    const m = /^(.*?)(Surveillance|Milestone(\d))$/i.exec(c);
    if (!m) return levelName(c);
    return m[3] ? t('msme.siteAssessment.milestoneLevel', '{level} milestone {milestone}', { level: levelName(m[1]), milestone: m[3] })
      : t('msme.siteAssessment.surveillanceLevel', '{level} surveillance', { level: levelName(m[1]) });
  });
  protected readonly crumbs = computed<Crumb[]>(() => this.isMilestone()
    ? [{ label: t('msme.siteAssessment.crumb.home', 'Home'), link: '/msme/dashboard' },
      { label: t('msme.siteAssessment.crumb.handholding', 'Handholding support'), link: '/msme/handholding' }, { label: this.levelTitle() }]
    : [{ label: t('msme.siteAssessment.crumb.home', 'Home'), link: '/msme/dashboard' },
      { label: t('msme.siteAssessment.crumb.certification', '{level} certification', { level: this.levelTitle() }), link: ['/msme/certification', this.certification()] },
      { label: t('msme.siteAssessment.crumb.page', 'Site assessment') }]);
  /**
   * 2026-12-18 (the user: the milestone page "not as per expectation ... make it similar to the logins design"): a handholding
   * milestone has the staff milestone page's header card (the unit as the title, the ZED ID, Handholding and the milestone as
   * chips) in place of the four facts boxes, and the staff page's Basic Information and Site Tour (left panel, Milestone switch).
   */
  protected readonly headTitle = computed(() => this.text(this.msme(), 'EnterpriseName') || this.text(this.basic(), 'EnterpriseName') || this.text(this.msme(), 'ZedId'));
  protected readonly headChips = computed<CaseChip[]>(() => {
    const chips: CaseChip[] = [];
    const zedId = this.text(this.msme(), 'ZedId');
    if (zedId) chips.push({ label: zedId, key: 'zed-id' });
    chips.push({ label: t('msme.siteAssessment.head.modeChip', 'Handholding'), tone: 'info', key: 'mode' });
    chips.push({ label: this.levelTitle(), tone: 'info', key: 'result' });
    const udyam = this.text(this.basic(), 'UdyogAadharNo');
    if (udyam) chips.push({ label: t('msme.siteAssessment.head.udyamChip', 'UDYAM {value}', { value: udyam }), key: 'udyam' });
    return chips;
  });
  /** The milestone of the page (1-3), from its type ("SilverMilestone2" → 2). */
  protected readonly milestoneNo = computed(() => Number(/Milestone(\d)$/i.exec(this.type() ?? '')?.[1] ?? 1));
  /** The site exterior / interior photos of every milestone, for the shared Basic Information. */
  protected readonly exteriorPhotos = computed<MilestonePhoto[]>(() =>
    (this.data()?.siteExteriorPhotos ?? []).flatMap((m) => m.photos.map((p) => asMilestonePhoto(p, p.ncCount ?? m.ncCount))));
  /** The site tour photos of every milestone, for the shared Site Tour. */
  protected readonly tourPhotos = computed<MilestonePhoto[]>(() => (this.data()?.siteTourPhotos ?? []).map((p) => asMilestonePhoto(p, p.ncCount)));

  /**
   * Parameters tab: the parameter list and the selected parameter. Handholding milestones show the basic diagnostic
   * conformance as status; the Silver / Gold report has no conformance for the unit, so it lists the parameters only.
   */
  protected readonly pn = new ParameterNav<SiteSection, SiteRequirement>({
    sections: () => this.data()?.sections ?? [],
    id: (s) => s.sectionCode ?? '',
    requirements: (s) => s.requirements,
    conformance: (r) => r.milestone?.['SaConformance'],
    exempted: (s) => this.exempted(s),
  });

  constructor() {
    effect(() => {
      const type = this.type();
      untracked(() => void this.load(type));
    });
  }

  protected select(tab: SiteTab): void {
    this.tab.set(tab);
  }

  protected openPreview(src: string | null): void {
    if (src) this.preview.set(src);
  }

  protected closePreview(): void {
    this.preview.set(null);
  }

  protected refresh(): void {
    void this.load(this.type());
  }

  // ----- template helpers -----

  /** Text of a column ('' when empty). */
  protected text(row: Row | null | undefined, column: string): string {
    const v = row?.[column];
    return v === null || v === undefined ? '' : String(v);
  }

  protected exempted(s: SiteSection): boolean {
    return s.isAssessmentExcempted === 'Yes';
  }

  protected photosOf(r: SiteRequirement, ncCount: number): SitePhoto[] {
    return r.photos.filter((p) => p.ncCount === ncCount);
  }

  private async load(type: string | null): Promise<void> {
    const request = ++this.request;
    this.error.set('');
    this.preview.set(null);
    if (!type) {
      this.data.set(null);
      this.error.set(t('msme.siteAssessment.error.invalidLevel', 'Invalid certification.'));
      return;
    }
    this.loading.set(true);
    try {
      const data = await firstValueFrom(this.api.get(type));
      if (request !== this.request) return;
      this.data.set(data);
      this.tab.set('basic');
    } catch (err) {
      if (request !== this.request) return;
      this.data.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}

/** A photo of this page's API in the staff milestone page's shape (the shared Basic Information and Site Tour take it). */
function asMilestonePhoto(p: SitePhoto, ncCount: number | null): MilestonePhoto {
  return {
    id: p.id ?? null, name: p.name, url: p.src, createdDate: p.createdDate, ncCount, assessorId: null,
    latitude: p.latitude ?? null, longitude: p.longitude ?? null, takenAt: p.takenAt ?? null,
  };
}
