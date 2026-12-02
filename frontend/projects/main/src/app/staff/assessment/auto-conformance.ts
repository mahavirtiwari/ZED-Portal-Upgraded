import { t } from '../../content/page-text';
import { CheckpointValue } from './checkpoint-dialog';

/** Conforms when every checkpoint is Yes, does not conform when all are answered and one is Partial / No, else Pending. */
export type AutoStatus = 'Yes' | 'No' | 'Pending';

export interface AutoConformance {
  status: AutoStatus;
  yes: number;
  partial: number;
  no: number;
  open: number;
}

/**
 * 2026-12-02 (the user: "keep it check point wise. if all are yes requirement will automatically conform"): the requirement's
 * conformance from its checkpoint answers, the same rule as the server (CheckpointAnswers.Decide), shown in the card's
 * CONFORMANCE · AUTOMATIC box and on its header chip, so the two never disagree.
 */
export function autoConformance(values: (CheckpointValue | null | undefined)[]): AutoConformance {
  const yes = values.filter((v) => v === 'Yes').length;
  const partial = values.filter((v) => v === 'Partial').length;
  const no = values.filter((v) => v === 'No').length;
  const open = values.length - yes - partial - no;
  const status: AutoStatus = !values.length || open > 0 ? 'Pending' : partial + no > 0 ? 'No' : 'Yes';
  return { status, yes, partial, no, open };
}

/** "3 Yes · 1 Partial · 2 not answered" (zero parts left out). */
export function autoCountLine(c: AutoConformance): string {
  return [
    c.yes ? t('staff.autoConformance.yes', '{count} Yes', { count: c.yes }) : '',
    c.partial ? t('staff.autoConformance.partial', '{count} Partial', { count: c.partial }) : '',
    c.no ? t('staff.autoConformance.no', '{count} No', { count: c.no }) : '',
    c.open ? t('staff.autoConformance.open', '{count} not answered', { count: c.open }) : '',
  ].filter(Boolean).join(' · ');
}

/** The chip's words: Conforms / Does not conform / Pending. */
export function autoLabel(s: AutoStatus): string {
  return s === 'Yes' ? t('staff.autoConformance.conforms', 'Conforms') : s === 'No' ? t('staff.autoConformance.doesNot', 'Does not conform') : t('staff.autoConformance.pending', 'Pending');
}
