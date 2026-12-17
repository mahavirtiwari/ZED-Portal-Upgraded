import { TestBed } from '@angular/core/testing';
import { CheckpointAnswerRow } from './cp-answer';
import { desktopStage, ncLines, ncRoundsRaised, siteStage, unitResult } from './da-details.layout';
import { caseAssessors } from './assessment-shared';

describe('desktop details step strip (2026-12-03, assessor UI check)', () => {
  it('follows a desktop + onsite flow like the site page, not the Bronze desktop-only steps', () => {
    const s = desktopStage({ AssessmentFlow: 'DesktopOnsite', BasicInfoStatus: '02-12-2026', CompletedOn: '02-12-2026', CertificationStatus: 13 });
    const labels = s.steps.map((x) => x.label);
    expect(labels).toContain('Site visit');
    expect(labels).toContain('Desktop verified');
    expect(labels).not.toContain('Allotted');
  });

  it('keeps the desktop-only steps for a desktop flow', () => {
    expect(desktopStage({ AssessmentFlow: 'Desktop' }).steps.map((x) => x.label)).toContain('Allotted');
  });
});

describe('agency audit (2026-12-05)', () => {
  it('dates the agency quality check with the certification day', () => {
    const s = siteStage({ AssessmentFlow: 'DesktopOnsite', IsCertified: true, CertificationStatus: 16, CertificationStatusDate: 'December 1, 2026', CompletedOn: 'December 1, 2026' });
    const qc = s.steps.find((x) => x.label === 'Agency quality check')!;
    expect(qc.note).toBeTruthy();
    expect(siteStage({ AssessmentFlow: 'DesktopOnsite', CertificationStatus: 15 }).steps.find((x) => x.label === 'Agency quality check')!.note).toBeNull();
  });

  it('names the remote assessor of a remote case (not "Desktop & site")', () => {
    const one = { DesktopAssessorId: 'A1', DesktopAssessorName: 'Asha', SiteAssessorId: 'A1', SiteAssessorName: 'Asha' };
    expect(caseAssessors({ ...one, ModeOfAssessment: 'Remote Assessment' }).map((a) => a.role)).toEqual(['Desktop & remote']);
    expect(caseAssessors({ ...one, ModeOfAssessment: 'Onsite Assessment' }).map((a) => a.role)).toEqual(['Desktop & site']);
    expect(caseAssessors({ DesktopAssessorId: 'A1', SiteAssessorId: 'A2', ModeOfAssessment: 'Remote Assessment' }).map((a) => a.role)).toEqual(['Desktop', 'Remote']);
  });
});

describe('checkpoint answer, read only (2026-12-03)', () => {
  it('lists the ticked action items without the "tick at least one" prompt', async () => {
    const fixture = TestBed.createComponent(CheckpointAnswerRow);
    fixture.componentRef.setInput('value', 'No');
    fixture.componentRef.setInput('actions', ['Train the staff', 'Write the policy']);
    fixture.componentRef.setInput('stored', ['Write the policy']);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).not.toContain('tick at least one');
    expect(el.querySelector('input[type=checkbox]')).toBeNull();
    expect([...el.querySelectorAll('[data-action-items] li')].map((li) => li.textContent!.trim())).toEqual(['Write the policy']);
  });
});

describe('result after the agency sign-off (2026-12-17, certification e2e)', () => {
  it('is no longer "In progress" once the agency passed the case', () => {
    expect(unitResult({ CertificationStatus: 16, AssessmentFlow: 'DesktopOnsite' }).label).toBe('Assessment completed');
    expect(unitResult({ CertificationStatus: 6, AssessmentFlow: 'Desktop' }).label).toBe('Assessment completed');
    expect(unitResult({ CertificationStatus: 6, AssessmentFlow: 'DesktopOnsite' }).label).toBe('Desktop verified');
    expect(unitResult({ CertificationStatus: 15, AssessmentFlow: 'DesktopOnsite' }).label).toBe('In progress');
  });

  it('dates "Desktop verified" with the desktop verification day', () => {
    const s = siteStage({ AssessmentFlow: 'DesktopOnsite', CertificationStatus: 15, DesktopVerificationCompleted: 'December 17, 2026' });
    expect(s.steps.find((x) => x.label === 'Desktop verified')!.note).toBe('17 Dec 2026');
  });
});

describe('partial rejection and NC rounds past their date (2026-12-17, certification e2e)', () => {
  it('names a partial rejection in the result chip, with the review day when known', () => {
    expect(unitResult({ CertificationStatus: 17 }, { reviewBy: '2027-01-01T00:00:00' })).toEqual({ label: 'Partially rejected · review by 01 Jan 2027', tone: 'bad' });
    expect(unitResult({ CertificationStatus: 7 }).label).toBe('Partially rejected');
    expect(unitResult({ CertificationStatus: 99 }).label).toBe('Rejected');
  });

  it('counts the rounds really raised: NcCount 6 is the "past the rounds" marker', () => {
    expect(ncRoundsRaised({ NcCount: 2 })).toBe(2);
    expect(ncRoundsRaised({ NcCount: 6, Nc1Status: 1 })).toBe(1);
    expect(ncRoundsRaised({ NcCount: 6, Nc1Raised: 'December 1, 2026', Nc2Raised: 'December 5, 2026' })).toBe(2);
    expect(ncRoundsRaised({ NcCount: 6 })).toBe(5);
  });

  it('marks the last round never answered, not "Closed"', () => {
    const m = { CertificationStatus: 17, NcCount: 6, Nc1Status: 1, Nc1Raised: 'December 1, 2026' };
    expect(ncLines(m)).toEqual([{ round: 1, raised: '01 Dec 2026', replied: '', state: 'Unanswered' }]);
    // A round the unit replied to and the assessor reviewed stays Closed.
    expect(ncLines({ ...m, Nc1Status: 2, Nc1Submitted: 'December 3, 2026' })[0].state).toBe('Closed');
  });
});
