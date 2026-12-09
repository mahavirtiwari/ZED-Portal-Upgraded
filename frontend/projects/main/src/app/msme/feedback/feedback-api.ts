import { t } from '../../content/page-text';
import { levelName } from '../shared/levels';

/** A feedback card (api/msme/feedback/pending, api/feedback-link): the step, what it is about and its form. */
export interface PendingFeedback {
  id: number;
  step: string;
  level: string | null;
  milestone: number | null;
  schemeCode: string | null;
  topic: string | null;
  question: string;
  reasons: string[];
  createdOn: string;
  status: string;
  /** 2026-12-09: the step's form (the fields that are on, in order). */
  fields?: FeedbackField[];
}

/** 2026-12-09: a field of a step's form (the Admin's): star rating, Yes / No, one choice, several choices or a comment. */
export type FeedbackFieldType = 'rating' | 'yesno' | 'choice' | 'multichoice' | 'comment';

export interface FeedbackField {
  key: string;
  label: string;
  type: FeedbackFieldType;
  options: string[];
  required: boolean;
  /** Only on the Admin's form (the unit is sent the fields that are on). */
  enabled?: boolean;
}

/** The answer of a card: field key → stars (1-5), "Yes" / "No", the choice, the choices, the comment. */
export interface FeedbackAnswer {
  answers: Record<string, number | string | string[]>;
}

/** An answer as stored with the response (dbo.FeedbackResponses.Answers): the field as it was asked and the answer. */
export interface StoredFeedbackAnswer {
  key: string;
  label: string;
  type: FeedbackFieldType;
  value?: string | null;
  values?: string[] | null;
}

/** The steps' names (Admin → Texts, msme.feedback.step.*). */
export function stepName(step: string): string {
  switch (step) {
    case 'assessment': return t('msme.feedback.step.assessment', 'Assessment completed');
    case 'certificate': return t('msme.feedback.step.certificate', 'Certificate issued');
    case 'milestone': return t('msme.feedback.step.milestone', 'Handholding milestone completed');
    case 'surveillance': return t('msme.feedback.step.surveillance', 'Surveillance done');
    case 'incentive': return t('msme.feedback.step.incentive', 'Incentive paid');
    default: return step;
  }
}

/** What a card is about, under its step: the level, the milestone, the scheme. */
export function aboutText(f: Pick<PendingFeedback, 'step' | 'level' | 'milestone' | 'topic' | 'schemeCode'>): string {
  const level = levelName(f.level);
  switch (f.step) {
    case 'milestone':
      return level
        ? t('msme.feedback.about.milestoneLevel', 'Milestone {n} of {level} handholding', { n: f.milestone ?? '', level })
        : t('msme.feedback.about.milestone', 'Milestone {n} of handholding', { n: f.milestone ?? '' });
    case 'surveillance':
      return level ? t('msme.feedback.about.surveillance', '{level} surveillance', { level }) : '';
    case 'incentive':
      return f.topic ?? f.schemeCode ?? '';
    default:
      return level ? t('msme.feedback.about.level', '{level} certification', { level }) : '';
  }
}
