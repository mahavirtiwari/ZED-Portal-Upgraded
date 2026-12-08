import { t } from '../content/page-text';

/**
 * 2026-12-08 (the product owner, STATUS-NAMESv2): one name per status code (MsmeCertifications.CertificationStatus) and assessment
 * flow, on main's staff pages. The case's flow is its stored one (MsmeCertifications.AssessmentFlow), else its level's; the API
 * sends it resolved (CaseFlow). The Admin edits each name in Administration → Texts (page "Case status"); the server reads the
 * same keys (Zed.Portal CaseStatusNames: keep both lists in step). 0 = registered, the fee not paid yet.
 */
export type CaseFlow = 'Desktop' | 'DesktopOnsite' | 'DesktopRemote' | 'Onsite' | 'Remote';

const FLOWS: readonly CaseFlow[] = ['Desktop', 'DesktopOnsite', 'DesktopRemote', 'Onsite', 'Remote'];

/** A flow in its canonical spelling; Desktop + Onsite when unknown (the flow of the legacy Silver / Gold). */
export function caseFlow(flow: unknown): CaseFlow {
  const f = String(flow ?? '').trim().toLowerCase();
  return FLOWS.find((x) => x.toLowerCase() === f) ?? 'DesktopOnsite';
}

/** The status's name in the case's flow; "Status {code}" for a code the flow does not use. */
export function caseStatusName(code: number | null | undefined, flow: unknown): string {
  const f = caseFlow(flow);
  const c = Number(code ?? 0) || 0;
  const remote = f === 'Remote' || f === 'DesktopRemote';
  const desk = f === 'Desktop' || f === 'DesktopOnsite' || f === 'DesktopRemote';
  switch (c) {
    case 0: return t('staff.caseStatus.registered.label', 'Registered');
    case 1: return t('staff.caseStatus.paymentDone.label', 'Payment done');
    case 2: return desk
      ? t('staff.caseStatus.documentsSubmitted.label', 'Documents submitted')
      : t('staff.caseStatus.allottedToAgency.label', 'Allocated to AA');
    case 3: return t('staff.caseStatus.desktopVerification.label', 'Desktop verification in progress');
    case 4: return t('staff.caseStatus.desktopNc.label', 'NC raised');
    case 5: return f === 'Desktop'
      ? t('staff.caseStatus.desktopDone.label', 'Desktop assessment done')
      : t('staff.caseStatus.desktopQualityCheck.label', 'Quality check (DV) pending');
    case 6:
      switch (f) {
        case 'Desktop': return t('staff.caseStatus.certified.label', 'Certified');
        case 'DesktopRemote': return t('staff.caseStatus.desktopApprovedRemote.label', 'QC Completed (DV) – RA schedule is pending');
        case 'Onsite': return t('staff.caseStatus.onsiteSchedulePending.label', 'SA schedule is pending');
        case 'Remote': return t('staff.caseStatus.remoteSchedulePending.label', 'RA schedule is pending');
        default: return t('staff.caseStatus.desktopApprovedOnsite.label', 'QC Completed (DV) – SA schedule is pending');
      }
    case 7:
    case 17: return t('staff.caseStatus.partialRejected.label', 'Partial Rejected');
    case 8: return remote ? t('staff.caseStatus.remoteScheduled.label', 'RA scheduled') : t('staff.caseStatus.onsiteScheduled.label', 'SA scheduled');
    case 9: return remote
      ? t('staff.caseStatus.remoteInProgress.label', 'RA in progress (parameter distributed)')
      : t('staff.caseStatus.onsiteInProgress.label', 'SA in progress (parameter distributed)');
    case 13: return remote
      ? t('staff.caseStatus.remoteSubmitted.label', 'RA submitted')
      : t('staff.caseStatus.onsiteSubmitted.label', 'SA submitted through mobile app');
    case 14: return remote ? t('staff.caseStatus.remoteNc.label', 'NC raised (RA)') : t('staff.caseStatus.onsiteNc.label', 'NC raised (SA)');
    case 15: return remote
      ? t('staff.caseStatus.remoteQualityCheck.label', 'Quality check (RA) pending')
      : t('staff.caseStatus.onsiteQualityCheck.label', 'Quality check (SA) pending');
    case 16: return t('staff.caseStatus.certified.label', 'Certified');
    case 99: return t('staff.caseStatus.finalRejected.label', 'Final Rejected');
    default: return t('staff.caseStatus.other.label', 'Status {code}', { code: c });
  }
}
