/**
 * New (2026-12-03, the product owner approved the Feedback module): the unit's feedback in the app, on the main mobile host's
 * Msme/GetFeedback, SubmitFeedback, SkipFeedback and SubmitFeedbackTicket (Zed.Main.MobileApi MsmeController.Feedback.cs). The
 * same items and tickets as the web dashboard's "Your feedback" band and its My feedback page. Every wording is an Admin text
 * (Admin → Texts, "MSME app", app.msme.feedback.*).
 */
import { useCallback, useSyncExternalStore } from 'react';
import { htmlToPlain, type AppTexts, type BaseServiceResponse } from '@zed/shared';
import { useMsme } from './app/context';
import { levelName } from './models';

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
}

export interface FeedbackReply {
  reply: string;
  repliedOn: string;
  status: string;
}

/** A feedback, suggestion or complaint of the unit, with the ZED team's replies. */
export interface FeedbackTicket {
  id: number;
  ticketNo: string;
  category: string;
  subCategory: string | null;
  subject: string;
  message: string;
  hasAttachment: boolean;
  channel: string;
  status: string;
  openedOn: string;
  resolvedOn: string | null;
  replies: FeedbackReply[];
}

/** A sub-category of the ticket form (Admin → Feedback → Settings). */
export interface FeedbackCategory {
  id: number;
  category: string;
  name: string;
}

export type FeedbackResponse = BaseServiceResponse & {
  pending?: FeedbackItem[] | null;
  tickets?: FeedbackTicket[] | null;
  categories?: FeedbackCategory[] | null;
};

export const FEEDBACK_CATEGORIES = ['Feedback', 'Suggestion', 'Complaint'] as const;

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

export function stepName(t: FeedbackT, step: string): string {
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
  switch (item.step) {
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

export function ticketStatusName(t: FeedbackT, status: string): string {
  switch (status) {
    case 'Open':
      return t('status.open');
    case 'InProgress':
      return t('status.inProgress');
    case 'Resolved':
      return t('status.resolved');
    default:
      return status;
  }
}

export function categoryName(t: FeedbackT, category: string): string {
  switch (category) {
    case 'Feedback':
      return t('category.feedback');
    case 'Suggestion':
      return t('category.suggestion');
    case 'Complaint':
      return t('category.complaint');
    default:
      return category;
  }
}

/** The words of a star count (1 Very poor ... 5 Excellent). */
export function starWords(t: FeedbackT, stars: number): string {
  return stars >= 1 && stars <= 5 ? t('card.star' + stars) : '';
}

/** The ticket form's checks, in the order of the web page; null when it can be sent. */
export function ticketProblem(
  t: FeedbackT,
  form: { subCategories: number; subId: number | null; subject: string; message: string },
): string | null {
  if (form.subCategories > 0 && form.subId === null) return t('form.subCategoryError');
  if (!form.subject.trim()) return t('form.subjectError');
  if (!form.message.trim()) return t('form.messageError');
  return null;
}
