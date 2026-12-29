import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { Row, SiteAssessmentApi, SiteAssessmentData, SiteCheckpoint, SitePhoto, SiteProduct, SiteRequirement, SiteSection, canonicalSiteAssessment } from './site-assessment.api';
import { TextPipe, t } from '../../content/page-text';
import { Crumb } from '../shared/page-head';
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
import { ProductBlock, ProductPartTemplate } from '../../staff/case-overview/product-blocks';
import { BasicCellTemplate, BasicCompare, BasicInfo, BasicRow, MSME_FORM, SA_COLUMNS, basicRows } from '../../staff/case-overview/basic-compare';
import { SiteTourCards, SiteTourPhoto } from '../../staff/site-tour-cards';
import { PhotoMeta, PhotoName, photoTime } from '../../staff/photo-caption';
import { CpCard, CpEvidence, CpFile, checkpointFiles } from '../../staff/assessment/cp-card';
import type { Checkpoint } from '../../staff/assessment/checkpoint-dialog';

export type SiteTab = 'basic' | 'tour' | 'parameters';

/**
 * Read-only report of the MSME's site (onsite/remote) assessment for Silver/Gold, or of a
 * handholding milestone. Port of Views/Msme/SiteAssessmentInfo.cshtml (MSME view). The assessor and
 * agency controls of the old page (validate, edit remarks, final submit, photo capture) are not part
 * of it; Bootstrap tabs and the image modal are signal-controlled markup.
 */
@Component({
  selector: 'zed-msme-site-assessment',
  imports: [RouterLink, NgTemplateOutlet, RequirementVideo, TextPipe, CaseHeader, DashIcon, MilestoneBasicInfo, MilestoneSiteTour,
    BasicCompare, BasicCellTemplate, ProductPartTemplate, SiteTourCards, PhotoMeta, PhotoName, CpCard],
  // 2026-12-18 (the user: "make it similar to the logins design"): a handholding milestone has the staff milestone page's tab bar
  // and cards (UNIT_VIEW_STYLES); 2026-12-21 the Silver / Gold report too (the staff site page's design, read-only).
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
    chips.push(this.isMilestone()
      ? { label: t('msme.siteAssessment.head.modeChip', 'Handholding'), tone: 'info', key: 'mode' }
      : { label: t('msme.siteAssessment.head.siteChip', 'Site assessment'), tone: 'info', key: 'mode' });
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

  // ----- 2026-12-21 (the user: the applicant's site page "not as per instruction"): Silver / Gold in the staff site page's design,
  // read-only: no Validate, Edit, Remarks or Capture; the unit sees its answers, the photos and the documents, never an
  // assessor's verdict or checkpoint answer (the page never showed them). Desktop and site stay apart.

  /** Both apps' Basic Information forms (labels, order); null until loaded or when they could not be read. */
  protected readonly basicInfo = signal<BasicInfo | null>(null);
  protected readonly basicFailed = signal(false);
  /** 2026-12-29: the products one block each, on a case whose form asks the details of each product; null: the lists as before. */
  protected readonly productBlocks = computed<ProductBlock[] | null>(() => this.basicInfo()?.products ?? null);
  /** The page's own row of a block's product on one side (its photos and check). */
  protected blockProduct(b: ProductBlock, side: 'da' | 'sa'): SiteProduct | null {
    const s = b[side];
    return (s && (this.data()?.products ?? []).find((p) => (p.source ?? 'da') === s.source && Number(p.id) === s.id)) || null;
  }
  /** The products the unit declared (desktop) and those seen at the unit (added there, or photographed). */
  protected readonly daProducts = computed(() => (this.data()?.products ?? []).filter((p) => (p.source ?? 'da') === 'da'));
  protected readonly siteProducts = computed(() => (this.data()?.products ?? []).filter((p) => p.source === 'sa' || p.photos.length > 0));
  /** 2026-12-21 (the user chose "Move to Site column"): the declared products the site assessor took no photo of. */
  protected readonly siteUnphotographed = computed(() => this.daProducts().filter((p) => !p.photos.length));
  /** The site assessor has filled the site side in (else the Site column says "Not captured yet"). */
  protected readonly saCaptured = computed(() => {
    const d = this.data();
    return SA_COLUMNS.some((c) => this.text(this.assessment(), c).replace(/^-$/, '').trim() !== '')
      || (d?.rawMaterials ?? []).some((r) => this.text(r, 'ModeOfAssessment') === 'SA')
      || this.siteProducts().length > 0 || !!d?.saSiteExterior?.length;
  });
  protected readonly basicRowsAll = computed<BasicRow[]>(() => {
    const d = this.data();
    const a = this.assessment();
    const raw = (mode: string) => (d?.rawMaterials ?? []).filter((r) => (this.text(r, 'ModeOfAssessment') || 'DA') === mode)
      .map((r) => ({ rawMaterialName: this.text(r, 'RawMaterialName'), rawMaterialPercentage: this.text(r, 'Percentage'), countryName: this.text(r, 'CountryName') }));
    const products = (list: SiteProduct[]) => list.map((p) => ({ name: p.productName ?? '', exported: p.exported ?? '' }));
    const sitePhotos = !!d?.saSiteExterior?.length;
    return basicRows(this.basicInfo(),
      { column: (c) => this.text(a, c), products: products(this.daProducts()), raw: raw('DA'), custom: {} },
      { column: (c) => this.text(a, c), products: products(this.siteProducts()), raw: raw('SA'), custom: {} },
      this.saCaptured()).map((r) => (r.key === 'siteExteriorPhotos' && sitePhotos && !r.sa.asked ? { ...r, sa: { ...r.sa, asked: true } } : r));
  });
  protected readonly basicTitle = computed(() => this.basicInfo()?.forms.find((f) => f.form === MSME_FORM)?.section || t('staff.saDetails.basic.fallbackTitle', 'Basic Information'));
  /** The site tour photos in the staff site tour's shape (filed under the Admin's sections by id). */
  protected readonly tourCards = computed<SiteTourPhoto[]>(() => (this.data()?.siteTourPhotos ?? []).filter((p) => !!p.src)
    .map((p) => ({ id: p.id ?? null, name: p.name, url: p.src, createdDate: p.createdDate })));

  /** The two product tables' column widths (the same on both sides, so they line up), as the staff site page. */
  protected productColumnWidth(key: string, count: number): string {
    if (count !== 4) return `${92 / Math.max(1, count)}%`;
    return key === 'productName' ? '30%' : key === 'exported' ? '14%' : '24%';
  }

  protected productColumnLabel(columns: { key: string; label: string }[], key: string): string {
    return columns.find((c) => c.key === key)?.label ?? '';
  }

  /** A requirement without checkpoints (or the surveillance photos) as one row of the same design. */
  protected readonly blankCp: Checkpoint = {
    id: 0, requirementId: 0, optionCode: '', text: '', actions: [], evidences: [], desktop: null, site: null, baseline: null, review1: null, review2: null,
  };

  /** The requirement's checkpoints in the staff checkpoint card's shape (no answers). */
  protected checkpointsOf(r: SiteRequirement): Checkpoint[] {
    return (r.checkpoints ?? []).map((c: SiteCheckpoint) => ({
      id: c.id, requirementId: 0, optionCode: c.optionCode, text: c.text, actions: [],
      evidences: c.evidences.map((e) => ({ id: e.id, name: e.name, mandatory: e.mandatory, uploaded: false, verified: null })),
      desktop: null, site: null, baseline: null, review1: null, review2: null,
    }));
  }

  /** The unit's documents of one checkpoint (by the Admin's evidence names; the rest to the checkpoints without a list). */
  protected cpDocs(c: Checkpoint, all: Checkpoint[], r: SiteRequirement): CpEvidence[] {
    const files: CpFile[] = r.evidences.map((e) => ({ name: e.evidenceName ?? '', url: e.url, date: '' }));
    return checkpointFiles(c, all, files);
  }

  /** The requirement's site photos as evidence rows: the photo's name and when it was taken (the unit's page gets no location). */
  protected cpPhotos(photos: readonly SitePhoto[]): CpEvidence[] {
    return photos.filter((p) => !!p.src).map((p) => {
      const time = photoTime(p.createdDate);
      return {
        name: (p.name ?? '').trim() || t('staff.cpCard.photo', 'Photo taken on site'), photo: true, url: p.src, time,
        detail: time ? t('staff.photoCaption.capturedOn', 'Captured on {date}', { date: time }) : '',
      };
    });
  }

  /** The checkpoint's sub-points (the option of the same text, else the one in its place). */
  protected subsOf(r: SiteRequirement, c: Checkpoint, i: number): string[] {
    const norm = (v: string | null | undefined) => (v ?? '').trim().toLowerCase();
    const o = r.options.find((x) => norm(x.optionName) === norm(c.text)) ?? (r.options.length === (r.checkpoints ?? []).length ? r.options[i] : undefined);
    return (o?.subOptions ?? []).filter((x): x is string => !!x);
  }

  protected cpFallback(n: number): string {
    return t('staff.saDetails.params.checkpoints.number', 'Checkpoint {number}', { number: n });
  }

  protected async loadBasicInfo(): Promise<void> {
    const d = this.data();
    if (!d || d.kind !== 'assessment') return;
    const request = this.request;
    this.basicFailed.set(false);
    try {
      // A surveillance visit asks the level's own forms.
      const info = await firstValueFrom(this.api.basicInfo(d.certification.replace(/Surveillance$/, '')));
      if (request === this.request) this.basicInfo.set(info);
    } catch {
      if (request !== this.request) return;
      this.basicInfo.set(null);
      this.basicFailed.set(true);
    }
  }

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
      this.basicInfo.set(null);
      this.tab.set('basic');
      if (data.kind === 'assessment') void this.loadBasicInfo();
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
