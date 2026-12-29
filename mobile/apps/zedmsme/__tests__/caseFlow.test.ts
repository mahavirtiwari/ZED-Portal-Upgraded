import { certificationCardState } from '../src/components/CertificationCard';
import { certificationStatus } from '../src/components/CertificationStatusDialog';
import { caseFlowOf, isDesktopLevel, type CertificationDetails, type MsmeStatus } from '../src/models';

// 2026-12-18 (the user: "Whatever admin login said, you have to follow that"): each card lists its case's own steps.
const details = (status: number, assessmentFlow?: string): CertificationDetails =>
  ({ status, nc1Status: 0, nc2Status: 0, nc3Status: 0, nc4Status: 0, nc5Status: 0, finalSubmitDone: true, assessmentFlow }) as CertificationDetails;

describe("a level's steps follow its case's flow", () => {
  it("takes the case's flow before the level's (Admin) flow", () => {
    const status = { silver: details(4, 'Desktop'), gold: details(2) } as unknown as MsmeStatus;
    expect(caseFlowOf(status, 'Silver', 'DesktopOnsite')).toBe('Desktop');
    expect(caseFlowOf(status, 'Gold', 'DesktopOnsite')).toBe('DesktopOnsite');
    expect(caseFlowOf(null, 'Gold', null)).toBeNull();
  });

  it('a Silver case taken as Desktop only shows no visit dot, certified on the site scale (4)', () => {
    const s = certificationCardState(details(4, 'Desktop'), false, false, 'Desktop');
    expect(s.statusText).toBe('Completed');
    expect(s.two).toBe('completed');
    expect(s.three).toBeNull();
    // The same Silver taken as Desktop + Onsite keeps its visit dot.
    expect(certificationCardState(details(4), false, false, 'DesktopOnsite').three).toBe('completed');
  });

  // 2026-12-29 (the user's rule 31): the card says what became of the certificate; an older server sends no status.
  it.each([
    ['UPGRADED', 'Upgraded'], ['EXPIRED', 'Expired'], ['SUSPENDED', 'Suspended'], ['WITHDRAWN', 'Withdrawn'],
    ['ACTIVE', 'Completed'], [null, 'Completed'], [undefined, 'Completed'],
  ])('a certified level whose certificate is %s says %s', (certificateStatus, text) => {
    const silver = { ...details(4), certificateStatus } as CertificationDetails;
    expect(certificationCardState(silver, false, false, 'DesktopOnsite').statusText).toBe(text);
    const bronze = { ...details(3), certificateStatus } as CertificationDetails;
    expect(certificationCardState(bronze, true, false, 'Desktop').statusText).toBe(text);
  });

  it("a Silver Desktop only case's open NC is on the desktop dot; with a visit it is on the visit's", () => {
    const open = (status: number, flow: string) => ({ ...details(status, flow), statusOfNc: 1, nc1Status: 1 }) as CertificationDetails;
    expect(certificationCardState(open(2, 'Desktop'), false, false, 'Desktop').two).toBe('nc');
    const visit = certificationCardState(open(3, 'DesktopOnsite'), false, false, 'DesktopOnsite');
    expect([visit.two, visit.three]).toEqual(['completed', 'nc']);
  });

  it("a Silver Desktop only case's status list has the desktop step and no visit", () => {
    const s = certificationStatus('Silver', { ApplicationReceived: 'x', DesktopVerification: 'Completed on Dec 18, 2026' }, true, 'Desktop');
    expect(s.steps.map(x => x.title)).toEqual(['Basic Information and Document Upload', 'Desktop Verification', 'Get Certified!', 'Avail Incentives']);
    expect(s.steps[1]?.reached).toBe(true);
  });

  it('a Bronze case with a visit (server mode Site) lists the onsite step by its flow', () => {
    const status = { bronze: { ...details(3, 'DesktopOnsite'), assessmentMode: 'Site' } } as unknown as MsmeStatus;
    expect(isDesktopLevel('Bronze', status)).toBe(false);
    const s = certificationStatus('Bronze', { ApplicationReceived: 'x', ScheduledOn: 'Scheduled' }, isDesktopLevel('Bronze', status), caseFlowOf(status, 'Bronze'));
    expect(s.steps.map(x => x.title)).toEqual(['Basic Information and Document Upload', 'Desktop Verification', 'Onsite Assessment', 'Get Certified!', 'Avail Incentives']);
  });
});
