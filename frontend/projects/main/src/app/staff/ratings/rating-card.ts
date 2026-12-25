import { Component, computed, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import {
  RatingCardData, ratingMeasureCount, ratingMeasureHint, ratingMeasureName, ratingMonthLabel, ratingRangeLabel, ratingSystemName, ratingTypeName, score,
} from './ratings.api';

/**
 * 2026-12-03 (approved Ratings module): a login's rating card: the month's overall out of 5 (provisional until the month is frozen),
 * the three sources with their weights (a source without data is left out and the others re-weighted: "not enough data"), the
 * performance measures and the 12-month trend, in the TAT dashboard's look. Feedback is shown as an average and a count only.
 */
@Component({
  selector: 'zed-rating-card',
  imports: [TextPipe],
  templateUrl: './rating-card.html',
  styleUrl: './rating-card.scss',
})
export class RatingCard {
  readonly card = input.required<RatingCardData>();
  /** Shows the login's name and type above the score (the drawers; the My rating page has them in its title). */
  readonly showName = input(false);

  protected readonly score = score;
  protected readonly measureName = ratingMeasureName;
  protected readonly measureHint = ratingMeasureHint;

  protected readonly current = computed(() => this.card().current);
  protected readonly monthLabel = computed(() => ratingRangeLabel(this.card().fromMonth, this.card().month));
  /** 2026-12-15: more than one month: their average. */
  protected readonly isRange = computed(() => !!this.card().fromMonth && this.card().fromMonth !== this.card().month);

  /** 2026-12-15 (approved): what the figure is based on: the cases and the units' answers. */
  protected readonly basis = computed(() => {
    const c = this.current();
    if (!c) return '';
    const parts: string[] = [];
    if (c.caseCount !== null && c.caseCount !== undefined) parts.push(t('staff.ratings.card.basedOnCases', 'Based on {count} cases', { count: c.caseCount }));
    if (c.feedbackCount) parts.push(c.feedbackCount === 1
      ? t('staff.ratings.card.unitAnswerOne', '1 unit answer') : t('staff.ratings.card.unitAnswers', '{count} unit answers', { count: c.feedbackCount }));
    return parts.join(' · ');
  });

  /** 2026-12-15 (approved): a month below the Admin's minimum shows no score: "1 case of 3 needed". */
  protected readonly needed = computed(() => {
    const c = this.current();
    const min = this.card().minimumCases ?? 0;
    if (!c || c.overall !== null || this.isRange() || min <= 0 || c.caseCount === null || c.caseCount === undefined || c.caseCount >= min) return '';
    return t('staff.ratings.card.casesNeeded', '{count} of {minimum} cases needed', { count: c.caseCount, minimum: min });
  });
  protected readonly who = computed(() => {
    const e = this.card().entity;
    return `${ratingTypeName(e.type)} · ${ratingSystemName(e.system)}`;
  });

  /** The three sources, each with its weight and bar (out of 5). */
  protected readonly sources = computed(() => {
    const c = this.current();
    const w = this.card().weights;
    return [
      { key: 'feedback', name: t('staff.ratings.source.feedback', 'MSME feedback'), value: c?.feedback ?? null, weight: w.feedback,
        note: c && c.feedbackCount ? (c.feedbackCount === 1 ? t('staff.ratings.card.answerOne', '1 answer') : t('staff.ratings.card.answers', '{count} answers', { count: c.feedbackCount })) : '' },
      { key: 'performance', name: t('staff.ratings.source.performance', 'Performance'), value: c?.performance ?? null, weight: w.performance, note: '' },
      { key: 'supervisor', name: t('staff.ratings.source.supervisor', 'Supervisor rating'), value: c?.supervisor ?? null, weight: w.supervisor, note: '' },
    ].filter((s) => s.weight > 0).map((s) => ({ ...s, width: s.value === null ? 0 : (100 * s.value) / 5 }));
  });

  protected readonly measures = computed(() =>
    (this.current()?.measures ?? []).filter((m) => m.enabled).map((m) => ({ ...m, width: m.score === null ? 0 : (100 * m.score) / 5 })));

  protected readonly trend = computed(() =>
    this.card().trend.map((p) => ({ ...p, label: ratingMonthLabel(p.month), height: p.overall === null ? 0 : (100 * p.overall) / 5 })));

  protected trendAria(p: { label: string; overall: number | null }): string {
    return p.overall === null
      ? t('staff.ratings.card.trendNone', '{month}: not enough data', { month: p.label })
      : t('staff.ratings.card.trendAria', '{month}: {score} out of 5', { month: p.label, score: score(p.overall) });
  }

  protected readonly measureCount = ratingMeasureCount;
}
