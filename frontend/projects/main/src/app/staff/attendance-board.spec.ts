import { TestBed } from '@angular/core/testing';
import { AttendanceBoard } from './attendance-board';

describe('AttendanceBoard (handholding, by milestone)', () => {
  it('names the two pictures of a face mismatch: the selfie and the registered photo', () => {
    // 2026-12-15 (the user): "I am not able to distinguish, which one is registered".
    const fixture = TestBed.createComponent(AttendanceBoard);
    fixture.componentRef.setInput('consultants', true);
    fixture.componentRef.setInput('milestones', true);
    fixture.componentRef.setInput('people', [{ ConsultantId: 'CC1', AssessorType: 'Lead Consultant', AssessorName: 'Harsha', ReferencePhotoUrl: '/ref.jpg' }]);
    fixture.componentRef.setInput('rows', [
      { ConsultantId: 'CC1', MileStoneNo: '1', RowNumber: 1, TimeStamps: '08 Dec 2026', LoginTime: '12:54 PM', LogoutTime: '12:56 PM',
        LoginPhotoUrl: '/in.jpg', LogoutPhotoUrl: '/out.jpg', LoginFaceStatus: 'Mismatch', LogoutFaceStatus: 'Match' },
    ]);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const cell = (k: string) => el.querySelector(`[data-punch="${k}"]`)!;
    const tags = (k: string) => Array.from(cell(k).querySelectorAll('.abm-pic')).map((b) => [b.querySelector('img')!.getAttribute('src'), b.querySelector('em')?.textContent?.trim() ?? '']);
    expect(tags('in')).toEqual([['/in.jpg', 'Selfie'], ['/ref.jpg', 'Registered']]);
    // A matched punch shows its selfie alone, unnamed.
    expect(tags('out')).toEqual([['/out.jpg', '']]);
  });

  // 2026-12-17 (the user: "the visit ends only with a punch-out after the closing meeting is held").
  it('marks a punch-out before the closing meeting as a break and the first after it as the end of the visit', () => {
    const fixture = TestBed.createComponent(AttendanceBoard);
    fixture.componentRef.setInput('consultants', true);
    fixture.componentRef.setInput('milestones', true);
    fixture.componentRef.setInput('people', [{ ConsultantId: 'CC1', AssessorType: 'Lead Consultant', AssessorName: 'Harsha' }]);
    fixture.componentRef.setInput('rows', [
      { ConsultantId: 'CC1', MileStoneNo: '1', RowNumber: 1, TimeStamps: '17 Dec 2026', LoginTime: '09:00 AM', LogoutTime: '01:00 PM', LogoutKind: 'Break' },
      { ConsultantId: 'CC1', MileStoneNo: '1', RowNumber: 1, TimeStamps: '17 Dec 2026', LoginTime: '02:00 PM', LogoutTime: '05:30 PM', LogoutKind: 'VisitEnd' },
      { ConsultantId: 'CC1', MileStoneNo: '1', RowNumber: 1, TimeStamps: '17 Dec 2026', LoginTime: '05:40 PM', LogoutTime: '05:50 PM', LogoutKind: null },
    ]);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(Array.from(el.querySelectorAll('[data-punch-kind]')).map((k) => k.textContent!.trim())).toEqual(['Break', 'Visit ended']);
  });

  it('shows a punch dated later than it was received in red (2026-12-30)', () => {
    const fixture = TestBed.createComponent(AttendanceBoard);
    fixture.componentRef.setInput('people', [{ ConsultantId: 'SA1', AssessorType: 'Lead Assessor', AssessorName: 'Asha' }]);
    fixture.componentRef.setInput('rows', [{
      ConsultantId: 'SA1', RowNumber: 1, TimeStamps: '30 Dec 2026', LoginTime: '10:00 AM', LogoutTime: '07:00 PM',
      LoginReceived: null, LoginAhead: false, LogoutReceived: '30 Dec 2026, 04:00 PM', LogoutAhead: true,
    }]);
    fixture.detectChanges();
    const notes = [...(fixture.nativeElement as HTMLElement).querySelectorAll('[data-punch-received]')];
    expect(notes.map((x) => x.textContent!.trim())).toEqual(['Time does not match: received on 30 Dec 2026, 04:00 PM']);
    expect(notes[0].classList.contains('ab-ahead')).toBe(true);
  });
});
