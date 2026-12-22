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
  /** 2026-12-09 (migration 0153): a form the Admin added: its name (null for the standard five). */
  name?: string | null;
  /** The module the form is about: Certification, Handholding, Surveillance or Incentives. */
  module?: string | null;
  /** 2026-12-22 (migration 0266): the stage it was asked at, the case's status name then (null for items asked before). */
  stageName?: string | null;
}

/**
 * 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given"; approved
 * design): a feedback the unit gave, read only (api/msme/feedback/mine). askedOn / givenOn are UTC ("…Z"); channel Web, App or Email.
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
  channel: string;
  stars: number | null;
  answers: StoredFeedbackAnswer[];
}

/** The Feedback page's lists: the cards still to answer (until answered: no "Not now", 2026-12-22) and the feedback given. */
export interface MyFeedback {
  waiting: PendingFeedback[];
  given: GivenFeedback[];
}

/** The four modules, in the page's order (the filter). */
export const FEEDBACK_MODULES = ['Certification', 'Handholding', 'Surveillance', 'Incentives'] as const;

/** The module of a card: its own, or (an older server's card) its step's. */
export function moduleOf(f: { step: string; module?: string | null }): string {
  if (f.module) return f.module;
  switch (f.step) {
    case 'milestone': return 'Handholding';
    case 'surveillance': return 'Surveillance';
    case 'incentive': return 'Incentives';
    default: return 'Certification';
  }
}

/** A module's name (Admin → Texts, msme.feedback.module.*). */
export function moduleName(module: string | null | undefined): string {
  switch (module) {
    case 'Handholding': return t('msme.feedback.module.handholding', 'Handholding');
    case 'Surveillance': return t('msme.feedback.module.surveillance', 'Surveillance');
    case 'Incentives': return t('msme.feedback.module.incentives', 'Incentives');
    default: return t('msme.feedback.module.certification', 'Certification');
  }
}

/** Where a feedback was given. */
export function channelName(channel: string): string {
  switch (channel) {
    case 'App': return t('msme.feedback.channel.app', 'ZED MSME app');
    case 'Email': return t('msme.feedback.channel.email', 'E-mail link');
    default: return t('msme.feedback.channel.web', 'Web');
  }
}

type StageSource = Pick<PendingFeedback, 'step' | 'level' | 'milestone' | 'topic' | 'schemeCode' | 'module' | 'name' | 'stageName'>;

/**
 * 2026-12-22 (the user: "note at what stage he has given the feedback"): the stage of a card or a given feedback, what it is about
 * and the stage it was asked at: "Bronze · Submitted by the assessor", "Gold handholding · Milestone 1 · Deliverables accepted
 * by the MSME". An item asked before the stage was kept is named by its form.
 */
export function stageTitle(f: StageSource): string {
  const stage = f.stageName || stepName(f.step, f.name);
  const level = levelName(f.level);
  let about: string;
  switch (stepOfModule(f.step, f.module)) {
    case 'milestone':
      about = f.milestone
        ? (level ? t('msme.feedback.stage.milestoneLevel', '{level} handholding · Milestone {n}', { level, n: f.milestone }) : t('msme.feedback.stage.milestone', 'Handholding · Milestone {n}', { n: f.milestone }))
        : (level ? t('msme.feedback.stage.handholdingLevel', '{level} handholding', { level }) : '');
      break;
    case 'surveillance':
      about = level ? t('msme.feedback.about.surveillance', '{level} surveillance', { level }) : '';
      break;
    case 'incentive':
      about = f.topic ?? f.schemeCode ?? '';
      break;
    default:
      about = level;
  }
  return about ? t('msme.feedback.stage.title', '{about} · {stage}', { about, stage }) : stage;
}

/** Under the stage: the form's name when the stage is the case's status (it then differs from the form). */
export function stageForm(f: StageSource): string {
  return f.stageName ? stepName(f.step, f.name) : '';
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

/** The steps' names (Admin → Texts, msme.feedback.step.*); a form the Admin added by its own name. */
export function stepName(step: string, name?: string | null): string {
  if (name) return name;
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
export function aboutText(f: Pick<PendingFeedback, 'step' | 'level' | 'milestone' | 'topic' | 'schemeCode' | 'module'>): string {
  const level = levelName(f.level);
  switch (stepOfModule(f.step, f.module)) {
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

/** The standard step whose wording a form uses: its own, or for a form the Admin added its module's (2026-12-09). */
function stepOfModule(step: string, module?: string | null): string {
  switch (module) {
    case 'Handholding': return 'milestone';
    case 'Surveillance': return 'surveillance';
    case 'Incentives': return 'incentive';
    case 'Certification': return step === 'certificate' ? step : 'assessment';
    default: return step;
  }
}
