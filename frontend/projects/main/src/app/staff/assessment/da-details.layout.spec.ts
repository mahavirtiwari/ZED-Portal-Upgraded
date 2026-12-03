import { TestBed } from '@angular/core/testing';
import { CheckpointAnswerRow } from './cp-answer';
import { desktopStage } from './da-details.layout';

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
