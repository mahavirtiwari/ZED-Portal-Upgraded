import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { PageHead } from '../../../msme/shared/page-head';
import { staffCrumbs } from '../../staff-crumbs';
import { ToastService } from '../../toast';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../../content/content-text';
import { TextPipe, t } from '../../../content/page-text';
import { RecommendationPage, TuApi } from './tu.api';

/**
 * "Recommend / View Recommended Technologies" after Handholding milestone 3 (port of Frontend/Technology/Index.cshtml):
 * the unit's lead consultant selects 1 to 10 technologies, reviews the summary, confirms and submits once; the CO and
 * the master admin see the recommendation. A fixed counter shows "Selected: n/10"; while the lead consultant cannot
 * recommend (PreviousRecomInProgress and the other reasons the API gives) the list stays visible and the reason
 * replaces PROCEED. Route: /staff/consultancy/technology/:zedId/:level
 * 2026-11-19 ("All page wording"): every wording is the Admin's (Texts → Page wording, staff.techRecommendation.*) or the
 * standard one here and in the template; the note and the pledge stay HTML texts (zed-text).
 */
@Component({
  selector: 'zed-staff-technology-recommendation',
  imports: [FormsModule, NgTemplateOutlet, ContentTextComponent, PageHead, TextPipe],
  templateUrl: './technology-recommendation.html',
  styles: `
    table tbody tr td { font-size: 14px; }
    .section-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px 16px; margin-bottom: 12px; }
    .section-head h4 { font-size: 16px; font-weight: 700; color: var(--zt-ink); margin: 0; }
    .section-head .filter-bar { flex: 1 1 260px; justify-content: flex-end; }
    .description { white-space: pre-wrap; min-width: 220px; }
    .counter-block { position: fixed; top: 48%; right: 0; background-color: #b3e079; padding: 4px; border-top-left-radius: 4px; border-bottom-left-radius: 4px; z-index: 10; }
    .counter-block p { text-align: center; margin: 0; }
    .loadingdiv { position: fixed; inset: 0; background: rgba(0,0,0,.35); display: flex; align-items: center; justify-content: center; z-index: 2000; }
  `,
})
export class TechnologyRecommendationPage {
  private readonly api = inject(TuApi);
  private readonly route = inject(ActivatedRoute);

  protected readonly zedId = this.route.snapshot.paramMap.get('zedId') ?? '';
  protected readonly level = this.route.snapshot.paramMap.get('level') ?? '';
  /** 2026-11-17 (approved staff redesign): opened from Consultancy Completed. */
  protected readonly crumbs = computed(() =>
    staffCrumbs({ label: t('staff.techRecommendation.crumb', 'Consultancy Completed'), link: '/staff/assessment/completed' }, { label: this.zedId }));
  private readonly toast = inject(ToastService);

  protected readonly page = signal<RecommendationPage | null>(null);
  protected readonly chosen = signal<ReadonlySet<string>>(new Set());
  protected readonly search = signal('');
  protected readonly summary = signal(false);
  protected readonly confirmed = signal(false);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  /** Technologies whose description is unfolded (long descriptions show three lines). */
  protected readonly expanded = signal<ReadonlySet<string>>(new Set());

  protected readonly visible = computed(() => {
    const q = this.search().trim().toLowerCase();
    return (this.page()?.technologies ?? []).filter((t) => !q || t.name.toLowerCase().includes(q));
  });
  protected readonly selectedList = computed(() => (this.page()?.technologies ?? []).filter((t) => this.chosen().has(t.code)));
  protected readonly max = computed(() => this.page()?.maxSelection ?? 10);

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const p = await firstValueFrom(this.api.recommendation(this.zedId, this.level));
      this.page.set(p);
      this.chosen.set(new Set(p.technologies.filter((t) => t.selected).map((t) => t.code)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected toggleText(code: string): void {
    this.expanded.update((set) => {
      const next = new Set(set);
      if (!next.delete(code)) next.add(code);
      return next;
    });
  }

  protected toggle(code: string, on: boolean): void {
    const next = new Set(this.chosen());
    if (on && next.size < this.max()) next.add(code);
    else next.delete(code);
    this.chosen.set(next);
  }

  protected async submit(): Promise<void> {
    if (!this.confirmed() || this.chosen().size === 0) return;
    this.saving.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.api.recommend(this.zedId, this.level, [...this.chosen()]));
      this.toast.success(r.message);
      this.summary.set(false);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }
}
