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
  /** Pending, or Skipped ("Not now", 2026-12-22: still listed under "To give"). */
  status?: string | null;
  /** 2026-12-22 (migration 0266): the stage it was asked at, the case's status name then (none for items asked before). */
  stageName?: string | null;
}

/** 2026-12-22: an answer of a given feedback, as it was asked that day. */
export interface GivenAnswer {
  key: string;
  label: string;
  type: string;
  value?: string | null;
  values?: string[] | null;
}

/**
 * 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given. Please keep
 * the same for the app also"): a feedback the unit gave, read only. askedOn / givenOn in Indian time, dd-MM-yyyy HH:mm.
 */
export interface GivenFeedback {
  id: number;
  step: string;
  level: string | null;
  milestone: number | null;
  schemeCode: string | null;
  topic: string | null;
  name: string | null;
  module: string;
  stageName: string | null;
  askedOn: string;
  givenOn: string;
  /** Web, App or Email. */
  channel: string;
  stars: number | null;
  answers: GivenAnswer[];
}

/** The answers of a card: question key → stars, "Yes" / "No", the choice, the choices, the comment. */
export type FeedbackAnswers = Record<string, number | string | string[]>;

export type FeedbackResponse = BaseServiceResponse & {
  /** The cards not put off (the Dashboard's card counts these). */
  pending?: FeedbackItem[] | null;
  /** 2026-12-22: every card still to answer, those put off with "Not now" too (an older server sends none: pending). */
  waiting?: FeedbackItem[] | null;
  /** 2026-12-22: the feedback the unit gave, newest first. */
  given?: GivenFeedback[] | null;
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

type StageOf = Pick<FeedbackItem, 'step' | 'level' | 'milestone' | 'schemeCode' | 'topic' | 'module' | 'name' | 'stageName'>;

/**
 * 2026-12-22 (the user: "note at what stage he has given the feedback"): what a card or a given feedback is about and the stage it
 * was asked at ("Bronze certification · Submitted by the assessor"); an item asked before the stage was kept: its form.
 */
export function stageTitle(t: FeedbackT, item: StageOf): string {
  const about = aboutText(t, item);
  const stage = item.stageName || stepName(t, item.step, item.name);
  return about ? `${about} · ${stage}` : stage;
}

/** Under the stage: the form's name when the stage is the case's status. */
export function stageForm(t: FeedbackT, item: StageOf): string {
  return item.stageName ? stepName(t, item.step, item.name) : '';
}

/** The module of a card: its own, or (an older server's card) its step's. */
export function moduleOf(item: { step: string; module?: string | null }): string {
  if (item.module) return item.module;
  switch (item.step) {
    case 'milestone': return 'Handholding';
    case 'surveillance': return 'Surveillance';
    case 'incentive': return 'Incentives';
    default: return 'Certification';
  }
}

/** The module's name. */
export function moduleText(t: FeedbackT, module: string | null | undefined): string {
  switch (module) {
    case 'Handholding': return t('module.handholding');
    case 'Surveillance': return t('module.surveillance');
    case 'Incentives': return t('module.incentives');
    default: return t('module.certification');
  }
}

/** Where a feedback was given. */
export function channelText(t: FeedbackT, channel: string): string {
  switch (channel) {
    case 'App': return t('channel.app');
    case 'Email': return t('channel.email');
    default: return t('channel.web');
  }
}

/** The date of "dd-MM-yyyy HH:mm" (the lists show the day). */
export function dayOf(when: string | null | undefined): string {
  return (when ?? '').split(' ')[0] ?? '';
}

/** What a card is about: the level, the milestone or the incentive. */
export function aboutText(t: FeedbackT, item: Pick<FeedbackItem, 'step' | 'level' | 'milestone' | 'schemeCode' | 'topic' | 'module'>): string {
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
