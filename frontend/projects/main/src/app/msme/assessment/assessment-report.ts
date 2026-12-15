import { Component, HostListener, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { CertificationApi, CertificationData } from '../certification/certification.api';
import { AppFormValue, AssessmentApi, AssessmentReport, NcHelpReport, NcHelpRequirement, NcHelpTemplate, NonConformanceReport, Row, assessmentType } from './assessment.api';
import { FileItem, NcRequirementView, NcSectionView, SectionView, basicInfoSections, nonConformanceRounds, photosOfType } from './assessment-view';
import { ParameterNav } from '../shared/parameter-status';
import { ThreadMessage, hasContent, message } from '../shared/nc-thread';
import { Crumb, PageHead } from '../shared/page-head';
import { UnitFacts } from '../shared/unit-facts';
import { levelName } from '../shared/levels';
import { paramNo } from '../shared/parameter-number';
import { NcHelpCard } from './nc-help';
import { BasicInfoListStyle, BasicInfoPopupStyle, BasicInfoStyle } from './basic-info-style';

export type AssessmentMode = 'basic-info' | 'non-conformances';

type BasicTab = 'basicInfo' | 'esg' | 'elements';

/**
 * The MSME's view of its assessment. One component for the three old pages, which were copies of
 * the desktop assessor's review page:
 * - mode "basic-info": Views/Msme/BasicInfo.cshtml (Basic Information, ESG Checklist, Parameters / Document Uploaded);
 * - mode "non-conformances": Views/Msme/NonConformances.cshtml (Bronze) and NonConformancesSa.cshtml
 *   (Silver/Gold); the API says which one applies (variant "da" / "sa").
 * Read-only: the assessor and agency controls of the old scripts (validate, remarks, final submit,
 * document-opened timestamps) are not part of the MSME pages.
 */
@Component({
  selector: 'zed-msme-assessment-report',
  imports: [RouterLink, NgTemplateOutlet, PageHead, UnitFacts, TextPipe, NcHelpCard, BasicInfoStyle, BasicInfoListStyle, BasicInfoPopupStyle],
  templateUrl: './assessment-report.html',
  styleUrls: ['../shared/msme-page.scss', './assessment-report.scss'],
})
export class AssessmentReportView {
  readonly mode = input.required<AssessmentMode>();
  /** Route parameter :certification. */
  readonly certification = input.required<string>();

  private readonly api = inject(AssessmentApi);
  private readonly certifications = inject(CertificationApi);
  private request = 0;
  private loadedKey = '';

  protected readonly type = computed(() => assessmentType(this.certification()));
  /** 2026-11-14: the level's name ("Bronze", "Bronze surveillance") for the header and the facts strip. */
  protected readonly levelTitle = computed(() => {
    const c = this.type() ?? this.certification() ?? '';
    const base = c.replace(/Surveillance$/i, '');
    return base !== c ? t('msme.assessment.surveillanceLevel', '{level} surveillance', { level: levelName(base) }) : levelName(base);
  });
  protected readonly pageTitle = computed(() => this.mode() === 'basic-info'
    ? t('msme.assessment.basicTitle', '{level}: Basic information and documents', { level: this.levelTitle() })
    : t('msme.assessment.ncTitle', '{level}: Non-conformances', { level: this.levelTitle() }));
  protected readonly crumbs = computed<Crumb[]>(() => [
    { label: t('msme.assessment.crumb.home', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.assessment.crumb.certification', '{level} certification', { level: this.levelTitle() }), link: ['/msme/certification', this.certification()] },
    { label: this.mode() === 'basic-info' ? t('msme.assessment.crumb.basicInfo', 'Basic information') : t('msme.assessment.crumb.nc', 'Non-conformances') },
  ]);

  protected readonly loading = signal(false);
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  /** 2026-12-14 (the user): only the documents the unit uploaded (a generated time). */
  protected readonly uploaded = (evidences: readonly Row[]) => evidences.filter((e) => !!e['GeneratedTime']);
  protected readonly error = signal('');
  protected readonly unit = signal<CertificationData | null>(null);
  protected readonly basic = signal<AssessmentReport | null>(null);
  protected readonly nc = signal<NonConformanceReport | null>(null);
  /** 2026-12-04: the help on the open NC round (purpose, video, what to do, suggested templates); null when none or not loaded. */
  protected readonly ncHelp = signal<NcHelpReport | null>(null);

  protected readonly basicTab = signal<BasicTab>('basicInfo');
  protected readonly ncTab = signal(1);
  protected readonly preview = signal<string | null>(null);
  protected readonly product = signal<Row | null>(null);
  protected readonly rawMaterial = signal<Row | null>(null);

  protected readonly msme = computed<Row>(() => this.unit()?.msme ?? {});
  protected readonly udyam = computed(() => this.unit()?.basicInfo['UdyogAadharNo'] ?? '');
  protected readonly answers = computed<Row>(() => this.basic()?.assessment ?? {});

  protected readonly selfies = computed(() => photosOfType(this.basic()?.photos ?? [], 'Selfie'));
  /** 2026-12-14 (the user: "Selfie is missing"): answers to the Admin's own fields (an "MSME Selfie" photo field and the like). */
  protected readonly extra = signal<AppFormValue[]>([]);
  protected readonly extraPhotos = computed(() => this.extra().filter((v) => v.type === 'photo'));
  protected readonly extraOthers = computed(() => this.extra().filter((v) => v.type !== 'photo'));
  protected readonly exteriorPhotos = computed(() => photosOfType(this.basic()?.photos ?? [], 'SiteExteriorPhotos'));
  /** 2026-12-14 (design v2): the Basic Information photos the preview moves between (selfie, then site exterior). */
  protected readonly gallery = computed(() => [
    ...this.selfies().filter((p) => !!p['FileUrl']).map((p) => ({ url: this.value(p['FileUrl']), timeStamp: p['TimeStamp'], createdDate: p['CreatedDate'] })),
    ...this.extraPhotos().flatMap((v) => v.photoUrls.map((url) => ({ url, timeStamp: null as unknown, createdDate: null as unknown }))),
    ...this.exteriorPhotos().filter((p) => !!p['FileUrl']).map((p) => ({ url: this.value(p['FileUrl']), timeStamp: p['TimeStamp'], createdDate: p['CreatedDate'] })),
  ]);
  /** The previewed picture's place in the gallery; -1 for a picture from elsewhere (product, NC replies). */
  protected readonly previewIndex = computed(() => this.gallery().findIndex((g) => g.url === this.preview()));
  protected readonly sections = computed(() => (this.basic() ? basicInfoSections(this.basic()!) : []));
  /** Parameters tab: the parameter list and the selected parameter (the unit's report has no conformance: no status). */
  protected readonly pn = new ParameterNav<SectionView, SectionView['requirements'][number]>({
    sections: () => this.sections(),
    id: (s) => String(s.section['SectionCode'] ?? ''),
    requirements: (s) => s.requirements,
    conformance: () => null,
  });
  protected readonly esg = computed(() => (this.basic()?.esgCheckList ?? []).filter((e) => e['CheckListType'] === 'ESG'));
  protected readonly social = computed(() => (this.basic()?.esgCheckList ?? []).filter((e) => e['CheckListType'] === 'SOCIAL/OHS'));

  protected readonly rounds = computed(() => (this.nc() ? nonConformanceRounds(this.nc()!) : []));
  protected readonly round = computed(() => this.rounds().find((r) => r.number === this.ncTab()) ?? null);
  protected readonly siteVariant = computed(() => this.nc()?.variant === 'sa');
  /** NC tabs: the round's parameters that have requirements in it. */
  protected readonly ncSections = computed(() => (this.round()?.sections ?? []).filter((s) => s.requirements.length > 0));
  /**
   * NC tabs: the round's parameter list and the selected parameter. The unit's report has no conformance of the round, so
   * the progress counts the requirements the unit has answered.
   */
  protected readonly rn = new ParameterNav<NcSectionView, NcRequirementView>({
    sections: () => this.ncSections(),
    id: (s) => String(s.section['SectionCode'] ?? ''),
    requirements: (s) => s.requirements,
    conformance: (r) => (r.responded ? 'Yes' : null),
  });

  protected readonly backLink = computed(() => ['/msme/certification', this.certification()]);

  /** The help belongs to the open round's tab only (the round the unit is answering in the ZED MSME app). */
  protected readonly helpShown = computed(() => {
    const help = this.ncHelp();
    return !!help && help.requirements.length > 0 && this.round()?.number === help.ncCount;
  });

  /** A template's download address (only the unit's own open NC is served). */
  protected readonly sampleUrl = (template: NcHelpTemplate) => this.api.ncSampleUrl(this.type() ?? '', template);

  /** The help on a requirement card of the open round, else null. */
  protected helpFor(req: NcRequirementView): NcHelpRequirement | null {
    if (!this.helpShown()) return null;
    const sc = this.value(req.requirement['SectionCode']).trim();
    const rc = this.value(req.requirement['RequirementCode']).trim();
    return this.ncHelp()?.requirements.find((h) => h.sectionCode === sc && h.requirementCode === rc) ?? null;
  }

  constructor() {
    effect(() => {
      const type = this.type();
      const mode = this.mode();
      untracked(() => void this.load(type, mode));
    });
  }

  /**
   * NC tabs: the requirement's conversation up to the round shown, oldest first: per round the assessor's comment that
   * raised it (the first with the documents / photos it was raised on) and the unit's reply (comments and documents).
   */
  protected ncThread(req: NcRequirementView): ThreadMessage[] {
    const shown = this.round()?.number ?? 0;
    const same = (x: NcRequirementView) =>
      String(x.requirement['SectionCode']) === String(req.requirement['SectionCode']) && String(x.requirement['RequirementCode']) === String(req.requirement['RequirementCode']);
    const out: ThreadMessage[] = [];
    let first = true;
    for (const rv of this.rounds().filter((x) => x.number <= shown)) {
      const rq = rv.sections.flatMap((x) => x.requirements).find(same);
      if (!rq) continue;
      // From NC2 on, what the NC was raised on is the previous reply's documents, already in the conversation.
      const raisedOn = first ? rq.previous.filter((e) => !!e.url) : [];
      first = false;
      out.push(message('assessor', t('msme.assessment.thread.raisedLabel', 'NC{round} raised', { round: rv.number }), {
        date: this.value(rq.requirement['PreviousAssessorUpdatedDate']),
        text: this.value(rq.requirement['PreviousAssessorRemarks']),
        files: raisedOn.filter((e) => e.isPdf).map((e) => ({ name: e.label, url: e.url ?? '' })),
        pictures: raisedOn.filter((e) => !e.isPdf).map((e) => ({ name: e.label, url: e.url ?? '' })),
      }));
      if (rq.responded) {
        out.push(message('msme', t('msme.assessment.thread.roundLabel', 'NC{round}', { round: rv.number }), {
          date: this.value(rq.requirement['MsmeUpdatedDate']),
          text: this.value(rq.requirement['MsmeComments']),
          all: rq.current.map((e) => ({ name: this.value(e['EvidenceName']), url: this.value(e['FileUrl']) })),
        }));
      }
    }
    return out.filter(hasContent);
  }

  protected refresh(): void {
    void this.load(this.type(), this.mode());
  }

  /** VIEW on a photo: images open in the preview dialog, PDFs in a new tab (the files API serves them inline). */
  protected view(item: FileItem): void {
    if (!item.url) return;
    if (item.isPdf) window.open(item.url, '_blank', 'noopener');
    else this.preview.set(item.url);
  }

  /** The previous / next gallery photo, round the ends. */
  protected step(by: number): void {
    const list = this.gallery();
    const i = this.previewIndex();
    if (i < 0 || list.length < 2) return;
    this.preview.set(list[(i + by + list.length) % list.length].url);
  }

  /** Esc closes the open pop-up (the preview first); ← → move between the gallery photos. */
  @HostListener('document:keydown', ['$event'])
  protected onKey(e: KeyboardEvent): void {
    if (this.preview()) {
      if (e.key === 'Escape') this.preview.set(null);
      else if (e.key === 'ArrowLeft') this.step(-1);
      else if (e.key === 'ArrowRight') this.step(1);
    } else if (e.key === 'Escape') {
      this.product.set(null);
      this.rawMaterial.set(null);
    }
  }

  /** An answer as shown: "-" when empty. */
  protected shown(v: unknown): string {
    return this.value(v).trim() || '-';
  }

  /** Yes / No answers show as a green / red chip; other answers as text. */
  protected chipOf(v: unknown): string {
    const s = this.value(v).trim().toLowerCase();
    return s === 'yes' ? 'bi-yes' : s === 'no' ? 'bi-no' : '';
  }

  /** A value with its units ("28 Litre"); empty when there is no value. */
  protected joined(value: unknown, units: unknown): string {
    return this.value(value).trim() ? `${this.value(value).trim()} ${this.value(units).trim()}`.trim() : '';
  }

  protected value(v: unknown): string {
    return v === null || v === undefined ? '' : String(v);
  }

  private async load(type: string | null, mode: AssessmentMode): Promise<void> {
    const request = ++this.request;
    this.error.set('');
    // Refresh keeps the page on screen until the new data arrives; another certification starts empty.
    const key = `${mode}/${type}`;
    if (key !== this.loadedKey) {
      this.loadedKey = key;
      this.basic.set(null);
      this.nc.set(null);
      this.ncHelp.set(null);
      this.unit.set(null);
    }
    if (!type) {
      this.unit.set(null);
      this.error.set(t('msme.assessment.error.invalidLevel', 'Invalid certification.'));
      return;
    }
    this.loading.set(true);
    try {
      // The unit summary on the left is the certification page's data; the page still works without it.
      // 2026-12-14: the Basic information page has no facts strip, so it does not ask for it.
      const unit = mode === 'basic-info' ? Promise.resolve(null) : firstValueFrom(this.certifications.get(type)).catch(() => null);
      if (mode === 'basic-info') {
        // The Admin's own fields are an extra: the page works without them.
        const extra = firstValueFrom(this.api.appFormValues(type)).catch(() => [] as AppFormValue[]);
        const report = await firstValueFrom(this.api.basicInfo(type));
        if (request !== this.request) return;
        this.basic.set(report);
        this.extra.set(await extra);
        if (request !== this.request) return;
      } else {
        // The help is an extra: the page works without it. 2026-12-15: every level, Bronze too (a Bronze Desktop + Onsite case has
        // NC rounds; the server answers empty for a case without an open round).
        const help = firstValueFrom(this.api.ncHelp(type)).catch(() => null);
        const report = await firstValueFrom(this.api.nonConformances(type));
        if (request !== this.request) return;
        this.nc.set(report);
        this.ncHelp.set(await help);
        if (request !== this.request) return;
        if (!report.rounds.some((r) => r.number === this.ncTab())) this.ncTab.set(report.rounds[0]?.number ?? 1);
      }
      const u = await unit;
      if (request === this.request && u) this.unit.set(u);
    } catch (err) {
      if (request !== this.request) return;
      this.basic.set(null);
      this.nc.set(null);
      this.ncHelp.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}

/** Msme/BasicInfo/{certification}: "Basic Information & Documents Upload". */
@Component({
  selector: 'zed-msme-basic-info',
  imports: [AssessmentReportView],
  template: `<zed-msme-assessment-report mode="basic-info" [certification]="certification()" />`,
})
export class BasicInfoPage {
  readonly certification = input.required<string>();
}

/** Msme/NonConformances/{certification} (Bronze) and Msme/NonConformancesSa/{certification} (Silver/Gold). */
@Component({
  selector: 'zed-msme-non-conformances',
  imports: [AssessmentReportView],
  template: `<zed-msme-assessment-report mode="non-conformances" [certification]="certification()" />`,
})
export class NonConformancesPage {
  readonly certification = input.required<string>();
}
