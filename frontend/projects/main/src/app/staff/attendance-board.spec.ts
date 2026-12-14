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
});
