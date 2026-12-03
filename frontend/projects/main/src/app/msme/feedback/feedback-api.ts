import { t } from '../../content/page-text';
import { levelName } from '../shared/levels';

/** A feedback card (api/msme/feedback/pending, api/feedback-link): the step, what it is about, the Admin's question and reasons. */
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
}

/** The answer of a card. */
export interface FeedbackAnswer {
  stars: number;
  reasons: string[];
  comment: string;
}

export interface FeedbackCategory {
  id: number;
  category: string;
  name: string;
}

export interface FeedbackReply {
  reply: string;
  repliedOn: string;
  status: string;
}

/** A ticket of the unit's "My feedback" list. */
export interface MyFeedbackTicket {
  id: number;
  ticketNo: string;
  category: string;
  subCategory: string | null;
  subject: string;
  message: string;
  attachmentName: string | null;
  channel: string;
  status: string;
  openedOn: string;
  resolvedOn: string | null;
  replies: FeedbackReply[];
}

export const FEEDBACK_CATEGORIES = ['Feedback', 'Suggestion', 'Complaint'] as const;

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

/** A category's name (Admin → Texts, msme.feedback.category.*). */
export function categoryName(category: string): string {
  switch (category) {
    case 'Feedback': return t('msme.feedback.category.feedback', 'Feedback');
    case 'Suggestion': return t('msme.feedback.category.suggestion', 'Suggestion');
    case 'Complaint': return t('msme.feedback.category.complaint', 'Complaint');
    default: return category;
  }
}

/** A ticket status's name. */
export function ticketStatusName(status: string): string {
  switch (status) {
    case 'Open': return t('msme.feedback.status.open', 'Open');
    case 'InProgress': return t('msme.feedback.status.inProgress', 'In progress');
    case 'Resolved': return t('msme.feedback.status.resolved', 'Resolved');
    default: return status;
  }
}
