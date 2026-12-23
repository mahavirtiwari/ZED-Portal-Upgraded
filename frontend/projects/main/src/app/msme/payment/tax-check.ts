import { t } from '../../content/page-text';
import type { CheckoutRequest, GstState } from './payment.api';

export type YesNo = 'Yes' | 'No' | null;

/** The answers of the tax questions, as the payment pages keep them. */
export interface TaxAnswers {
  gstinApplicable: YesNo;
  gstin: string;
  tdsDeductible: YesNo;
  tds: CheckoutRequest['tds'];
  tan: string;
}

const GSTIN = /^([0][1-9]|[1-2][0-9]|[3][0-8])[A-Za-z]{5}[0-9]{4}[A-Za-z][1-9A-Za-z][zZ][0-9A-Za-z]$/;
const TAN = /^[A-Za-z]{4}[0-9]{5}[A-Za-z]$/;

/**
 * 2026-12-23 (the user: "Please show the error message at the time of data entry only"): whether what is typed can still become a right
 * number: it is completed with the rest of a right example. Once the box is left (`left`) an unfinished number is wrong too.
 * The ZED MSME app checks the same way (entryError, PaymentScreen.tsx).
 */
function fits(format: RegExp, example: string, typed: string, left: boolean): boolean {
  return format.test(left ? typed : typed + example.slice(typed.length));
}

/**
 * The message under the GSTIN box, or null. The first two digits are the GST code of the unit's state (the server's gstState); a
 * unit whose state is not known (null) keeps the 01 to 38 rule only. An empty box has no message here (it is "required").
 */
export function gstinEntryError(text: string, left: boolean, state: GstState | null | undefined): string | null {
  const v = text.trim();
  if (!v) return null;
  const digits = /^\d{1,2}/.exec(v)?.[0];
  if (state && digits && !state.code.startsWith(digits)) {
    return state.name
      ? t('msme.payment.gstin.stateError', 'The GSTIN of a unit in {state} starts with {code}. Please check the first two digits.', { state: state.name, code: state.code })
      : t('msme.payment.gstin.stateNoNameError', 'The GSTIN of this unit starts with {code}. Please check the first two digits.', { code: state.code });
  }
  // A first digit alone: 0 to 3 may still become a state's code (01 to 38).
  if (!left && /^[0-3]$/.test(v)) return null;
  return fits(GSTIN, '09ABCDE1234F1Z5', v, left) ? null : t('msme.payment.gstin.error', 'Please enter valid GSTIN.');
}

/** The message under the TAN box, or null. */
export function tanEntryError(text: string, left: boolean): string | null {
  const v = text.trim();
  return !v || fits(TAN, 'ABCD12345E', v, left) ? null : t('msme.payment.tan.error', 'Please enter valid TAN Number.');
}

/** Every tax question is answered and its number is right: the payment may go on. */
export function taxComplete(a: TaxAnswers, state: GstState | null | undefined): boolean {
  const gst = a.gstinApplicable === 'No' || (a.gstinApplicable === 'Yes' && !!a.gstin.trim() && !gstinEntryError(a.gstin, true, state));
  const tds = a.tdsDeductible === 'No' || (a.tdsDeductible === 'Yes' && !!a.tds && !!a.tan.trim() && !tanEntryError(a.tan, true));
  return gst && tds;
}
