import { DOCUMENT } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, ViewEncapsulation, computed, inject, input, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../content/page-text';
import { PRINT_PAGE, zedTitle } from '../report/report-page';
import { figurePages, glance, photoPages, withSavingsTable } from './case-study-layout';
import { CaseStudySweep } from './case-study-parts';
import { CaseStudyOwnerPage, CaseStudyPhotos } from './case-study-photos';
import { CaseStudyResults } from './case-study-results';
import { CaseStudySavingsPage } from './case-study-savings';
import { CaseStudyTable } from './case-study-table';
import { CaseStudyUnitPage } from './case-study-unit';
import { CASE_STUDY_PREVIEW_KEY, CASE_STUDY_PREVIEW_URL, CaseStudy, CaseStudyOptions, msmeCaseStudyUrl, staffCaseStudyUrl } from './case-study.api';

const orEmpty = (value: string | number | null | undefined): string => (value == null ? '' : String(value));

interface Section { id: string; label: string }

/**
 * The handholding case study as a page (2026-12-17; redesigned 2026-12-23, approved design docs/designs/case-study.html): cover,
 * the unit, results at a glance, the savings analysis (when savings were recorded at Milestone 3), all figures, before and after, the owner, back page. The report viewer's toolbar and A4 sheets with Print and Download PDF (the browser's "Save as PDF"; nothing is stored).
 * <ul>
 * <li>/msme/report/case-study/{level}: the signed-in unit's own (after it accepted the last milestone).</li>
 * <li>/staff/report/case-study/{level}/{zedId}: main's Admin; Consultancy's admins and the case's Consultant Organisation.</li>
 * <li>/staff/report/case-study/preview: Admin → Case Study Settings' preview, with the settings as edited (not yet saved).</li>
 * </ul>
 * Styles: global styles/_report.scss (the viewer) and one file a page (.cs-…, unencapsulated), under .cs-study.
 */
@Component({
  selector: 'zed-case-study-page',
  imports: [TextPipe, CaseStudySweep, CaseStudyUnitPage, CaseStudyResults, CaseStudySavingsPage, CaseStudyTable, CaseStudyPhotos, CaseStudyOwnerPage],
  templateUrl: './case-study-page.html',
  styleUrl: './case-study-page.scss',
  // The A4 sheets' styles apply to the whole page (and to print); all under .zed-report.cs-study.
  encapsulation: ViewEncapsulation.None,
})
export class CaseStudyPage implements OnInit {
  readonly level = input('', { transform: orEmpty });
  readonly zedId = input('', { transform: orEmpty });
  /** ?round=n: an earlier round of the level (the handholding page's "Earlier handholding"). */
  readonly round = input(0, { transform: (v: string | number | null | undefined) => Math.max(0, Math.trunc(Number(v) || 0)) });
  /** The preview route (route data). */
  readonly preview = input(false);

  private readonly http = inject(HttpClient);
  private readonly title = inject(Title);
  private readonly document = inject(DOCUMENT);
  private readonly print = inject(PRINT_PAGE);

  protected readonly study = signal<CaseStudy | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly zedTitle = zedTitle;

  /** The Results pages; none when nothing improved (or no figures were recorded). */
  protected readonly glance = computed(() => {
    const s = this.study();
    if (!s?.show.results) return null;
    const g = glance(s.groups, s.headlines.length + (s.savings?.headline ? 1 : 0));
    return g.improved ? g : null;
  });
  protected readonly figures = computed(() => (this.study()?.show.results ? withSavingsTable(figurePages(this.study()!.groups), this.study()!.savings?.items.length ?? 0) : []));
  protected readonly photos = computed(() => (this.study()?.show.photos ? photoPages(this.study()!.photos) : []));

  /** The page number each section starts on (the cover is 1, the unit 2). */
  protected readonly starts = computed(() => {
    const results = 3;
    const savings = results + (this.glance()?.pages.length ?? 0);
    const figures = savings + (this.study()?.savings ? 1 : 0);
    const photos = figures + this.figures().length;
    return { results, savings, figures, photos, owner: photos + this.photos().length };
  });

  protected readonly groupOf = (figure: string): string => this.study()?.groups.find((g) => g.figures.some((f) => f.key === figure))?.key ?? '';

  /** The pages shown, for the toolbar's buttons (a section switched off or without data is left out). */
  protected readonly sections = computed<Section[]>(() => {
    const s = this.study();
    if (!s) return [];
    const list: (Section | null)[] = [
      { id: 'cs-cover', label: t('common.caseStudy.coverChip', 'Cover') },
      { id: 'cs-unit', label: t('common.caseStudy.unit.title', 'About the unit') },
      this.glance() ? { id: 'cs-results', label: t('common.caseStudy.results.title', 'Results at a glance') } : null,
      s.savings ? { id: 'cs-savings', label: t('common.caseStudy.savings.title', 'Savings analysis') } : null,
      this.figures().length ? { id: 'cs-figures', label: t('common.caseStudy.results.table', 'All figures') } : null,
      this.photos().length ? { id: 'cs-photos', label: t('common.caseStudy.photos.title', 'Before and after') } : null,
      s.show.owner && s.owner ? { id: 'cs-owner', label: t('common.caseStudy.owner.title', 'Hear from the owner') } : null,
      { id: 'cs-back', label: t('common.caseStudy.closing.title', 'What comes next') },
    ];
    return list.filter((x) => x !== null);
  });

  protected scrollTo(id: string): void {
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected doPrint(): void {
    this.print();
  }

  protected downloadPdf(): void {
    const s = this.study();
    const before = this.title.getTitle();
    if (s?.fileName) this.title.setTitle(s.fileName);
    try {
      this.print();
    } finally {
      this.title.setTitle(before);
    }
  }

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    const level = this.level().trim();
    const zedId = this.zedId().trim();
    try {
      let s: CaseStudy;
      if (this.preview()) {
        let options: CaseStudyOptions | null = null;
        try {
          options = JSON.parse(localStorage.getItem(CASE_STUDY_PREVIEW_KEY) ?? 'null') as CaseStudyOptions | null;
        } catch {
          options = null;
        }
        const query = new URLSearchParams(this.document.location?.search ?? '');
        s = await firstValueFrom(this.http.post<CaseStudy>(CASE_STUDY_PREVIEW_URL, {
          options, zedId: query.get('zedId') || null, level: query.get('level') || null,
        }));
      } else {
        if (!/^[A-Za-z][A-Za-z0-9]{1,19}$/.test(level) || (zedId && !/^[A-Za-z0-9_]{1,50}$/.test(zedId))) {
          this.error.set(t('common.caseStudy.addressError', 'This case study address is not valid.'));
          return;
        }
        s = await firstValueFrom(this.http.get<CaseStudy>(zedId ? staffCaseStudyUrl(zedId, level, this.round()) : msmeCaseStudyUrl(level, this.round())));
      }
      this.study.set(s);
      this.title.setTitle(`ZED | ${t('common.caseStudy.title', 'Handholding Case Study')}`);
    } catch (err) {
      // 2026-12-17 (handholding test: a consultant kept out by Case Study Settings saw a bare "Forbidden").
      this.error.set(
        err instanceof HttpErrorResponse && err.status === 404
          ? t('common.caseStudy.notAvailableError', 'This case study is not available. It opens once the handholding is complete.')
          : err instanceof HttpErrorResponse && err.status === 403
            ? t('common.caseStudy.forbiddenError', 'This case study is not open to your login. The Admin chooses who can open case studies.')
            : apiErrorMessage(err),
      );
    } finally {
      this.loading.set(false);
    }
  }
}
