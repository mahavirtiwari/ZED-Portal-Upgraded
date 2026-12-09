/**
 * New (2026-12-03, the product owner approved the Feedback module): the unit's feedback in the app, on the main mobile host's
 * Msme/GetFeedback, SubmitFeedback and SkipFeedback (Zed.Main.MobileApi MsmeController.Feedback.cs): the same cards as the web
 * dashboard's "Your feedback" band. 2026-12-09 (the user: feedback on the processes, "not a ticketing system"; "create a section
 * for feedback form where we can customize the fields"): each card is its step's form of the Admin; no tickets. Every wording is an
 * Admin text (Admin → Texts, "MSME app", app.msme.feedback.*).
 */
import { useCallback, useSyncExternalStore } from 'react';
import { htmlToPlain, type AppTexts, type BaseServiceResponse } from '@zed/shared';
import { useMsme } from './app/context';
import { levelName } from './models';

/** 2026-12-09: a question of a step's form: star rating, Yes / No, one choice, several choices or a comment. */
export type FeedbackFieldType = 'rating' | 'yesno' | 'choice' | 'multichoice' | 'comment';

export interface FeedbackField {
  key: string;
  label: string;
  type: FeedbackFieldType;
  options: string[];
  required: boolean;
}

/** A step the unit is asked about (one card). */
export interface FeedbackItem {
  id: number;
  step: string;
  level: string | null;
  milestone: number | null;
  schemeCode: string | null;
  topic: string | null;
  question: string;
  reasons: string[];
  /** Indian time, dd-MM-yyyy HH:mm. */
  createdOn: string;
  /** 2026-12-09: the step's form (the questions that are on, in order); an older server sends none. */
  fields?: FeedbackField[] | null;
  /** 2026-12-09 (migration 0153): a form the Admin added: its name (also sent as `step`, so an older app shows it). */
  name?: string | null;
  /** The module the form is about: Certification, Handholding, Surveillance or Incentives. */
  module?: string | null;
}

/** The answers of a card: question key → stars, "Yes" / "No", the choice, the choices, the comment. */
export type FeedbackAnswers = Record<string, number | string | string[]>;

export type FeedbackResponse = BaseServiceResponse & {
  pending?: FeedbackItem[] | null;
};

/** The prefix of the feedback texts (backend ContentCatalogue.Apps.cs). */
export const FEEDBACK_TEXTS = 'app.msme.feedback.';

export type FeedbackFields = Record<string, string | number | null | undefined>;
export type FeedbackT = (key: string, fields?: FeedbackFields) => string;

/** A feedback text as plain text: the Admin's wording or the standard one; empty when the Admin switched it off. */
export function feedbackText(texts: AppTexts, key: string, fields?: FeedbackFields): string {
  const r = texts.get(FEEDBACK_TEXTS + key, fields);
  return r ? htmlToPlain(r.html).trim() : '';
}

/** `t(key, fields)` of the feedback screens, re-rendered when newer Admin texts arrive. */
export function useFeedbackTexts(): FeedbackT {
  const app = useMsme();
  const revision = useSyncExternalStore(
    l => app.texts.subscribe(l),
    () => app.texts.getRevision(),
  );
  // eslint-disable-next-line react-hooks/exhaustive-deps
  return useCallback((key: string, fields?: FeedbackFields) => feedbackText(app.texts, key, fields), [app, revision]);
}

/** "BRONZE" / "bronze" as Bronze; an added level by its code (ZEDX as ZED-X). */
export function feedbackLevel(level: string | null | undefined): string {
  const l = (level ?? '').trim();
  if (!l) return '';
  const lower = l.toLowerCase();
  if (lower === 'bronze' || lower === 'silver' || lower === 'gold') return lower.charAt(0).toUpperCase() + lower.slice(1);
  return levelName(l);
}

export function stepName(t: FeedbackT, step: string, name?: string | null): string {
  if (name) return name;
  switch (step) {
    case 'assessment':
    case 'certificate':
    case 'milestone':
    case 'surveillance':
    case 'incentive':
      return t('step.' + step);
    default:
      return step;
  }
}

/** What a card is about: the level, the milestone or the incentive. */
export function aboutText(t: FeedbackT, item: FeedbackItem): string {
  const level = feedbackLevel(item.level);
  switch (stepOfModule(item.step, item.module)) {
    case 'milestone':
      return t('about.milestone', { Milestone: item.milestone ?? '', Level: level }).replace(/\s+/g, ' ').trim();
    case 'surveillance':
      return level ? t('about.surveillance', { Level: level }) : '';
    case 'incentive':
      return item.topic ?? item.schemeCode ?? '';
    default:
      return level ? t('about.level', { Level: level }) : '';
  }
}

/** The standard step whose wording a card uses: its own, or for a form the Admin added its module's (2026-12-09). */
function stepOfModule(step: string, module?: string | null): string {
  switch (module) {
    case 'Handholding': return 'milestone';
    case 'Surveillance': return 'surveillance';
    case 'Incentives': return 'incentive';
    case 'Certification': return step === 'certificate' ? step : 'assessment';
    default: return step;
  }
}

/**
 * The questions of a card: the Admin's form; for an older server's card, its question as stars, its reasons as several choices
 * and a comment.
 */
export function formOf(t: FeedbackT, item: FeedbackItem): FeedbackField[] {
  if (item.fields?.length) return item.fields;
  return [
    { key: 'overall', label: item.question, type: 'rating', options: [], required: true },
    ...(item.reasons.length ? [{ key: 'reasons', label: t('card.reasons'), type: 'multichoice' as const, options: item.reasons, required: false }] : []),
    { key: 'comment', label: t('card.comment'), type: 'comment', options: [], required: false },
  ];
}

function answered(v: number | string | string[] | undefined): boolean {
  return Array.isArray(v) ? v.length > 0 : typeof v === 'number' ? v > 0 : typeof v === 'string' && v.trim().length > 0;
}

/** The first problem of the answers (a required question not answered, or nothing answered); null when they can be sent. */
export function answersProblem(t: FeedbackT, fields: FeedbackField[], answers: FeedbackAnswers): string | null {
  const missing = fields.find(f => f.required && !answered(answers[f.key]));
  if (missing) return missing.type === 'rating' ? t('card.pickStars') : t('card.answerRequired', { Question: missing.label });
  return fields.some(f => answered(answers[f.key])) ? null : t('card.pickStars');
}

/** The answers to send: trimmed, without the empty ones. */
export function cleanAnswers(answers: FeedbackAnswers): FeedbackAnswers {
  const out: FeedbackAnswers = {};
  for (const [k, v] of Object.entries(answers)) {
    const c = typeof v === 'string' ? v.trim() : v;
    if (answered(c)) out[k] = c;
  }
  return out;
}

/** The words of a star count (1 Very poor ... 5 Excellent). */
export function starWords(t: FeedbackT, stars: number): string {
  return stars >= 1 && stars <= 5 ? t('card.star' + stars) : '';
}
