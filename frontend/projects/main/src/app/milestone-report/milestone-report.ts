import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { withApiBase } from '../api-base';
import { CaseStudySweep } from '../case-study/case-study-parts';
import { figureLabel } from '../case-study/case-study-labels';
import { TextPipe, t } from '../content/page-text';
import type { ReportPage } from '../report/report.api';
import { GEARS, dayText, daysText, eventHeight, figurePages, openHeight, openItems, parameterPages, planHeight, results, rowPages, timePlan, TABLE_HEAD, ROOM } from './milestone-layout';
import { MilestoneClosing, closingHeight } from './milestone-closing';
import { MilestoneFigures } from './milestone-figures';
import { MilestoneParameters } from './milestone-parameters';
import { MilestoneFact, MilestoneFoot, MilestoneHead } from './milestone-parts';
import type { MilestoneDetail } from './milestone-report.api';
import { MilestoneResults, parameterRowHeight } from './milestone-results';
import { disclaimerIntro, disclaimerPoints, wayForwardTexts } from './milestone-texts';
import { MilestoneUnitPage } from './milestone-unit';
import { MilestoneVisit } from './milestone-visit';

/**
 * The handholding milestone report's pages (2026-12-23, approved design docs/designs/milestone-reports.html): cover, disclaimer,
 * unit overview, visit with the meetings and trainings, results, figures (milestones 1 and 3), every parameter with its
 * requirements and checkpoints as the milestone page shows them, what comes next, and the way forward. No evidence pictures.
 * The report page (report/report-page.ts) loads the data and has the toolbar, Print and Download PDF.
 */
@Component({
  selector: 'zed-milestone-report',
  imports: [
    TextPipe, CaseStudySweep, MilestoneHead, MilestoneFoot, MilestoneFact, MilestoneUnitPage, MilestoneVisit, MilestoneResults, MilestoneFigures, MilestoneParameters,
    MilestoneClosing,
  ],
  templateUrl: './milestone-report.html',
  styleUrl: './milestone-report.scss',
  // The A4 sheets' styles apply to the whole page (and to print); all under .ms-rep.
  encapsulation: ViewEncapsulation.None,
})
export class MilestoneReport {
  readonly report = input.required<ReportPage>();
  /** "ZED Silver". */
  readonly level = input.required<string>();

  protected readonly api = withApiBase;
  protected readonly gears = GEARS;
  protected readonly day = dayText;
  protected readonly days = daysText;
  protected readonly intro = disclaimerIntro;
  protected readonly points = disclaimerPoints;
  protected readonly wayForward = wayForwardTexts;

  protected readonly no = computed(() => this.report().milestone!.number);
  protected readonly detail = computed<MilestoneDetail>(() => this.report().milestone!.detail!);
  protected readonly unitName = computed(() => this.report().unit?.name ?? '');

  /** The parts and their pages, each numbered on from the one before (the cover is 1, the disclaimer 2, the unit 3). */
  protected readonly pages = computed(() => {
    const d = this.detail();
    const no = this.no();
    const visit = d.team.length || d.events.length ? rowPages(d.events, eventHeight, ROOM - 60 - (d.team.length ? 50 + Math.ceil(d.team.length / 3) * 112 : 0), ROOM) : [];
    const found = results(d, no);
    const resultRows = found.parameters.length ? rowPages(found.parameters, parameterRowHeight(found.parameters.length), no === 1 ? 640 : 590 - 32 * no, ROOM - 60) : [];
    const figures = figurePages(d.figures, no === 1, figureLabel);
    const parameters = parameterPages(d.parameters, no);

    // The time plan (milestone 1) or the open action items: under the last parameter page when they fit there, else on their own.
    const plan = no === 1 ? timePlan(d) : [];
    const open = no === 1 ? [] : openItems(d);
    const tableRows = plan.length ? plan.reduce((h, r) => h + planHeight(r), TABLE_HEAD) : open.length ? open.reduce((h, r) => h + openHeight(r), TABLE_HEAD) : 0;
    const used = parameters[parameters.length - 1]?.height ?? ROOM;
    const below = tableRows > 0 && used + tableRows <= ROOM;
    const planPages = below || !plan.length ? [] : rowPages(plan, planHeight, ROOM - 44, ROOM - 44);
    const openPages = below || !open.length ? [] : rowPages(open, openHeight, ROOM - 44, ROOM - 44);
    const closing = closingHeight(d, no);
    const lastTable = [...planPages, ...openPages].at(-1);
    /** The next steps stand under the table's last page when they fit there, else on a page of their own. */
    const closingBelow = lastTable ? lastTable.height + 44 + closing + 28 <= ROOM : false;

    const start = { visit: 4, results: 0, figures: 0, parameters: 0, tables: 0, closing: 0, way: 0 };
    start.results = start.visit + visit.length;
    start.figures = start.results + resultRows.length;
    start.parameters = start.figures + figures.length;
    start.tables = start.parameters + parameters.length;
    start.closing = start.tables + planPages.length + openPages.length;
    start.way = start.closing + (closingBelow ? 0 : 1);
    return { visit, found, resultRows, figures, parameters, plan: below ? plan : [], open: below ? open : [], planPages, openPages, closingBelow, start };
  });

  protected readonly status = computed(() => {
    const r = this.report();
    return r.draft ? t('common.report.ms.status.draft', 'Draft, not final yet') : r.rejected ? t('common.report.v3.j.rejected', 'Rejected') : '';
  });

  protected readonly visitHeading = computed(() =>
    this.detail().events.some((e) => e.kind === 'zed' || e.kind === 'plan')
      ? t('common.report.ms.visit.title', 'Visit, meetings and trainings') : t('common.report.ms.visit.titleMeetings', 'Visit and meetings'));

  protected readonly parameterHeading = computed(() => milestoneParametersTitle(this.no()));
  protected readonly parameterSub = computed(() => {
    switch (this.no()) {
      case 1: return t('common.report.ms.parameters.sub1', 'Every checkpoint, the gaps found and the handholding action plan');
      case 2: return t('common.report.ms.parameters.sub2', 'Every checkpoint at the start and now, with its action plan');
      default: return t('common.report.ms.parameters.sub3', 'Every checkpoint at the start and at each milestone');
    }
  });
  protected readonly nextSub = computed(() => {
    switch (this.no()) {
      case 1: return t('common.report.ms.next.sub1', 'What the unit does before milestone 2');
      case 2: return t('common.report.ms.next.sub2', 'What the unit does before milestone 3');
      default: return t('common.report.ms.next.sub3', 'What the unit does after the handholding');
    }
  });
}

export function milestoneParametersTitle(no: number): string {
  switch (no) {
    case 1: return t('common.report.ms.parameters.title1', 'Baseline study and action plan');
    case 2: return t('common.report.ms.parameters.title2', 'Progress review 1');
    default: return t('common.report.ms.parameters.title3', 'Progress review 2');
  }
}
