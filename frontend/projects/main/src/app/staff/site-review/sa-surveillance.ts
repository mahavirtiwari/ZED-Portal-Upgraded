import { TrackerStep } from '../../msme/shared/step-tracker';
import { DatesPipe } from '../date-text';
import { Component, computed, input, output, signal } from '@angular/core';
import { DETAILS_STYLES, text } from '../assessment/assessment-shared';
import { ReviewActionsBar } from '../monitoring/review-actions';
import { RemarksKind, ReviewActions } from '../monitoring/review.api';
import { Row, SaDetails, SaMeeting, SaOriginal, SaPhoto } from './site-review.api';
import { RequirementVideo } from '../../msme/shared/requirement-video';
import { ParameterChip, ParameterNav } from '../../msme/shared/parameter-status';
import { TextPipe, t } from '../../content/page-text';
import { CaseCard, CaseCell, CaseSummary, coords, mapLink } from '../case-overview/case-overview';
import { BeforeAccept } from '../case-overview/before-accept';
import { unitResult } from '../assessment/da-details.layout';
import { paramNo } from '../../msme/shared/parameter-number';

/** An "Edit Remarks" request for the parent's remarks pop-up. */
export interface SurveillanceRemarks {
  kind: RemarksKind;
  id: unknown;
  remarks: string | null | undefined;
}

/** One accordion panel of a tab: the surveillance block, then (MasterAdmin) the original certification's block. */
interface Block<T> {
  key: string;
  title: string;
  value: T;
  surveillance: boolean;
}

/**
 * Tabs 1-7 of the Surveillance portal's Assessment/SaDetails.cshtml, which put the surveillance next to the original
 * certification on main (old GetDaDetailsFromZedLive / GetSaDetailsFromZedLive): every tab shows the SURVEILLANCE block
 * and, to MasterAdmin only, the ONSITE block of the original assessment. Parameters follow main's sections (only
 * those with SurveMandatories for other roles, all of them for MasterAdmin) with main's site assessment (MasterAdmin)
 * and the surveillance's own result under each requirement. Without the original (QC, or main not reachable) the
 * surveillance's own sections are listed. Remarks edits and the review buttons are the parent's (agency, status 15).
 */
@Component({
  selector: 'zed-sa-surveillance-tab',
  imports: [ReviewActionsBar, RequirementVideo, CaseSummary, BeforeAccept, TextPipe, DatesPipe],
  templateUrl: './sa-surveillance.html',
  styles: [DETAILS_STYLES, `
    .surveillance-assessment { width: 200px; overflow: auto; vertical-align: middle !important; text-align: center; background-color: #f9cc53; }
    .surveillance-assessment p { font-weight: 600; font-size: 16px; }
    .section-toggle { cursor: pointer; }
    .block + .block { margin-top: 18px; }
    .recording-link {
      display: inline-block; background-color: var(--zt-mid); color: #fff; text-decoration: none; padding: 6px 12px;
      border-radius: 6px; font-weight: 600; font-size: 13px; transition: 0.3s;
    }
    .recording-link:hover { background-color: var(--zt-mid2); }
    .sv-real { display: inline-block; margin-left: 6px; background: #fdebc8; color: #7a4a00; font-size: 12px; border-radius: 4px; padding: 0 6px; }
  `],
})
export class SaSurveillanceTab {
  readonly tab = input.required<number>();
  readonly details = input.required<SaDetails>();
  /** Main's original certification; null for QC or when it is not available. */
  readonly original = input<SaOriginal | null>(null);
  /** MasterAdmin: also sees the original certification's blocks. */
  readonly admin = input(false);
  readonly review = input.required<ReviewActions>();
  /** 2026-12-06: the case's stages for the overview's timeline (the page's status steps). */
  readonly steps = input<TrackerStep[]>([]);
  readonly current = input(0);

  readonly preview = output<string>();
  readonly remarks = output<SurveillanceRemarks>();
  readonly done = output<string>();

  protected readonly t = text;
  /** 2026-12-03 (migration 0126): a parameter's number on screen (its "Shown as", else its code). */
  protected readonly no = paramNo;
  /** A parameter / requirement chip as shown (the code value stays in data-v). */
  protected readonly chipText = surveillanceChipText;
  /** Accordion panels the user closed (they open expanded, as before). */
  private readonly closed = signal<ReadonlySet<string>>(new Set());

  /** The original certification's unit row, or the surveillance's when the original is not loaded. */
  protected readonly main = computed<Row>(() => this.original()?.msme ?? this.details().msme);
  protected readonly sur = computed<Row>(() => this.details().msme);
  protected readonly mainLocation = computed<Row>(() => this.original()?.location ?? {});

  /**
   * 2026-12-02 (approved overview redesign): the overview as the two cards of the review pages. The unit card is the original
   * certification (its site assessment location is the address' map); the surveillance card holds the surveillance's agency,
   * assessor, dates, NC rounds, meeting link and location, and (MasterAdmin) the original assessment's date and agency.
   */
  protected readonly summaryCards = computed<CaseCard[]>(() => {
    const m = this.main();
    const s = this.sur();
    const ml = this.mainLocation();
    const sl = this.details().location;
    const v = (r: Row | null | undefined, c: string) => text(r, c);
    const idName = (r: Row | null | undefined, id: string, name: string) => ({ value: v(r, name) || v(r, id), sub: v(r, name) ? v(r, id) : '', personId: v(r, id) });
    const unit: CaseCell[] = [
      { label: t('staff.saDetails.surveillance.overview.unitName.label', 'Unit Name'), value: v(m, 'PUnitName'), key: 'unit-name' },
      { label: t('staff.saDetails.surveillance.overview.certification.label', 'Certification'), value: v(m, 'Certification'), strong: true, key: 'level' },
      { label: t('staff.saDetails.surveillance.overview.udyam.label', 'Udyam Registration Number'), value: v(m, 'UdyogAadharNo'), key: 'udyam' },
      { label: t('staff.saDetails.fact.samePan.label', 'Same PAN units'), samePan: v(m, 'ZedId') || this.details().zedId, key: 'same-pan' },
      { label: t('staff.saDetails.surveillance.overview.mode.label', 'Mode of Assessment'), value: v(m, 'ModeOfAssessment'), key: 'original-mode' },
      { label: t('staff.saDetails.surveillance.overview.certDate.label', 'Certification Date'), value: v(m, 'CompletedOn'), key: 'cert-date' },
    ];
    if (this.admin()) {
      unit.push(
        { label: t('staff.saDetails.surveillance.overview.agency.label', 'Agency Name'), ...idName(m, 'CertificationBodyUserId', 'AgencyName'), key: 'original-agency' },
        { label: t('staff.saDetails.surveillance.overview.saDate.label', 'Site Assessment Date'), value: v(m, 'AssessmentDate'), key: 'original-sa-date' },
      );
    }
    unit.push({
      label: t('staff.saDetails.surveillance.overview.address.label', 'Unit Address'), value: v(m, 'PlantAddress'), wide: true, key: 'address',
      // 2026-12-30 (the user): the unit is where its own site exterior picture was taken; a case without one: the assessor's.
      map: text(ml, 'Latitude') ? { coords: coords(ml['Latitude'], ml['Longitude']), url: mapLink(ml['Latitude'], ml['Longitude']) }
        : { coords: coords(ml['SaLatitude'], ml['SaLongitude']), url: mapLink(ml['SaLatitude'], ml['SaLongitude']) },
    });
    const result = unitResult(s);
    const work: CaseCell[] = [
      { label: t('staff.saDetails.surveillance.overview.surveillanceAgency.label', 'Surveillance Agency Name'), ...idName(s, 'CertificationBodyUserId', 'AgencyName'), key: 'agency' },
      { label: t('staff.saDetails.surveillance.overview.surveillanceAssessor.label', 'Surveillance Assessor Name'), ...idName(s, 'SiteAssessorId', 'SiteAssessorName'), key: 'assessor' },
      { label: t('staff.saDetails.surveillance.overview.mode.label', 'Mode of Assessment'), value: t('staff.saDetails.surveillance.overview.remoteMode.text', 'Remote Assessment'), key: 'mode' },
      { label: t('staff.saDetails.fact.result.label', 'Result'), value: result.label, chip: result.tone, key: 'result' },
      { label: t('staff.saDetails.surveillance.overview.surveillanceDate.label', 'Surveillance Assessment Date'), value: v(s, 'AssessmentDate'), key: 'sur-date' },
      { label: t('staff.saDetails.surveillance.overview.completed.label', 'Surveillance Assessment Completed On'), value: v(s, 'CompletedOn') || t('staff.caseOverview.notYet', 'Not yet'), key: 'completed' },
    ];
    for (const i of [1, 2, 3, 4, 5]) {
      if (v(s, `Nc${i}Raised`)) work.push({ label: t('staff.saDetails.surveillance.overview.ncRaised.label', 'Surveillance Non-Conformance {round} Raised On', { round: i }), value: v(s, `Nc${i}Raised`), key: `nc${i}-raised` });
      if (v(s, `Nc${i}Submitted`)) work.push({ label: t('staff.saDetails.surveillance.overview.ncSubmitted.label', 'Surveillance Non-Conformance {round} Submitted On', { round: i }), value: v(s, `Nc${i}Submitted`), key: `nc${i}-submitted` });
    }
    if (v(sl, 'SurLatitude')) {
      work.push({
        label: t('staff.saDetails.surveillance.location.surveillance.heading', 'Surveillance Assessment'), key: 'sur-location',
        value: coords(v(sl, 'SurLatitude'), v(sl, 'SurLongitude')), map: { coords: '', url: mapLink(v(sl, 'SurLatitude'), v(sl, 'SurLongitude')) },
      });
    }
    const link = this.details().surveillance?.meetingLink;
    if (link) {
      work.push({ label: t('staff.saDetails.surveillance.overview.meetingLink.label', 'Meeting link'), value: '', key: 'meeting',
        link: { label: t('staff.saDetails.surveillance.overview.joinButton', 'Click here to Join'), url: link } });
    }
    return [
      { title: t('staff.saDetails.surveillance.overview.unitCard.title', 'Unit'), icon: 'unit', cells: unit, key: 'unit' },
      { title: t('staff.saDetails.surveillance.overview.surveillanceCard.title', 'Surveillance'), icon: 'assessment', cells: work, key: 'assessment' },
    ];
  });

  protected readonly planBlocks = computed<Block<Row[]>[]>(() => {
    const d = this.details();
    const blocks: Block<Row[]>[] = [
      { key: 'plan-surveillance', title: t('staff.saDetails.surveillance.plan.heading', 'SURVEILLANCE ASSESSMENT PLAN'), value: d.surveillance?.planSections ?? d.sections, surveillance: true },
    ];
    const o = this.original();
    if (this.admin() && o) blocks.push({ key: 'plan-onsite', title: t('staff.saDetails.surveillance.plan.onsite.heading', 'ONSITE ASSESSMENT PLAN'), value: o.sections, surveillance: false });
    return blocks;
  });

  protected readonly openMeetings = computed(() => this.meetings('open', t('staff.saDetails.surveillance.openMeeting.heading', 'SURVEILLANCE OPEN MEETING'),
    t('staff.saDetails.surveillance.openMeeting.onsite.heading', 'ONSITE OPEN MEETING')));
  protected readonly closeMeetings = computed(() => this.meetings('close', t('staff.saDetails.surveillance.closeMeeting.heading', 'SURVEILLANCE CLOSE MEETING'),
    t('staff.saDetails.surveillance.closeMeeting.onsite.heading', 'CLOSE MEETING')));

  protected readonly tourBlocks = computed<Block<SaPhoto[]>[]>(() => {
    const blocks: Block<SaPhoto[]>[] = [{ key: 'tour-surveillance', title: t('staff.saDetails.surveillance.tour.heading', 'SURVEILLANCE SITE TOUR'), value: this.details().siteTour, surveillance: true }];
    const o = this.original();
    if (this.admin() && o) blocks.push({ key: 'tour-onsite', title: t('staff.saDetails.surveillance.tour.onsite.heading', 'ONSITE SITE TOUR'), value: o.siteTour, surveillance: false });
    return blocks;
  });

  /** Parameter sections: main's (non-admins: only SurveMandatories), or the surveillance's own without the original. */
  protected readonly sections = computed<Row[]>(() => {
    const o = this.original();
    if (!o) return this.details().sections;
    return this.admin() ? o.sections : o.sections.filter((s) => text(s, 'SurveMandatories'));
  });

  private readonly skeleton = computed(() => this.original() ?? this.details());

  /** Parameters tab: the parameter list (status from the surveillance's conformance) and the selected parameter. */
  protected readonly pn = new ParameterNav<Row, Row>({
    sections: () => this.sections(),
    id: (s) => text(s, 'SectionCode'),
    requirements: (s) => this.requirementsOf(s),
    conformance: (r) => this.surveillanceOf(r)?.['SaConformance'],
    exempted: (s) => text(s, 'IsAssessmentExcempted') === 'Yes',
  });

  // ------------------------------------------------------------------ view helpers

  protected isClosed(key: string): boolean {
    return this.closed().has(key);
  }

  protected togglePanel(key: string): void {
    this.closed.update((s) => flip(s, key));
  }

  protected requirementsOf(section: Row): Row[] {
    return this.skeleton().requirements.filter((r) => text(r, 'SectionCode') === text(section, 'SectionCode'));
  }

  protected optionsOf(r: Row): Row[] {
    return this.skeleton().options.filter((o) => text(o, 'SectionCode') === text(r, 'SectionCode') && text(o, 'RequirementCode') === text(r, 'RequirementCode'));
  }

  protected subOptionsOf(o: Row): Row[] {
    return this.skeleton().subOptions.filter(
      (s) => text(s, 'SectionCode') === text(o, 'SectionCode') && text(s, 'RequirementCode') === text(o, 'RequirementCode') && text(s, 'OptionCode') === text(o, 'OptionCode'),
    );
  }

  /** The surveillance's result for a requirement of main (same RequirementId); the requirement itself without the original. */
  protected surveillanceOf(r: Row): Row | undefined {
    if (!this.original()) return r;
    const id = text(r, 'RequirementId');
    return id ? this.details().requirements.find((x) => text(x, 'RequirementId') === id) : undefined;
  }

  protected photosOf(r: Row | undefined): SaPhoto[] {
    const p = r?.['Photos'];
    return Array.isArray(p) ? (p as SaPhoto[]) : [];
  }

  protected view(src: string | null | undefined): void {
    if (src) this.preview.emit(src);
  }

  protected edit(kind: RemarksKind, id: unknown, remarks: string | null | undefined): void {
    this.remarks.emit({ kind, id, remarks });
  }

  private meetings(kind: 'open' | 'close', surveillanceTitle: string, onsiteTitle: string): Block<SaMeeting | null>[] {
    const d = this.details();
    const blocks: Block<SaMeeting | null>[] = [
      { key: kind + '-surveillance', title: surveillanceTitle, value: kind === 'open' ? d.openMeeting : d.closeMeeting, surveillance: true },
    ];
    const o = this.original();
    if (this.admin() && o) blocks.push({ key: kind + '-onsite', title: onsiteTitle, value: kind === 'open' ? o.openMeeting : o.closeMeeting, surveillance: false });
    return blocks;
  }
}

function surveillanceChipText(value: ParameterChip): string {
  switch (value) {
    case 'Yes': return t('staff.saDetails.status.yes.chip', 'Yes');
    case 'No': return t('staff.saDetails.status.no.chip', 'No');
    case 'Partial': return t('staff.saDetails.status.partial.chip', 'Partial');
    case 'Pending': return t('staff.saDetails.status.pending.chip', 'Pending');
    case 'Exempt': return t('staff.saDetails.status.exempt.chip', 'Exempt');
    default: return value;
  }
}

function flip(set: ReadonlySet<string>, key: string): ReadonlySet<string> {
  const next = new Set(set);
  if (!next.delete(key)) next.add(key);
  return next;
}
