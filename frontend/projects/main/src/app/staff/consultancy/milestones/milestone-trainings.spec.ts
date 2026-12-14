import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MilestoneTrainings } from './milestone-trainings';
import type { MilestonePhoto } from './milestones.api';

const photo = (name: string, ncCount: number, assessorId: string | null = null): MilestonePhoto =>
  ({ id: null, name, url: `/files/${name.replace(/\s/g, '')}-${ncCount}-${assessorId}.jpg`, createdDate: 'December 01, 2026 04:06 PM', ncCount, assessorId });

// 2026-12-14 (the user chose option A): the trainings listed on the left, the chosen one on the right.
describe('MilestoneTrainings', () => {
  let fixture: ComponentFixture<MilestoneTrainings>;
  const el = () => fixture.nativeElement as HTMLElement;
  const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();

  function render(editable = false) {
    fixture = TestBed.createComponent(MilestoneTrainings);
    fixture.componentRef.setInput('zed', [{ Id: 7, NcCount: 1, AssessorId: 'ZEDCC4640', TrainingTopic: 'ZED basics', TrainingDate: '2026-12-01', TrainingTime: '4:05 PM', CreatedDate: 'December 01, 2026 04:06 PM', Remarks: '• Okay', Editable: editable }]);
    fixture.componentRef.setInput('zedPhotos', [photo('Training Photo', 1), photo('Attendance Sheet', 1)]);
    fixture.componentRef.setInput('plan', [
      { Id: 9, NcCount: 1, AssessorId: 'ZEDCC4641', AssessorRank: 'Co Consultant', TrainingTopic: 'Plan B', TrainingDate: '2026-12-01', TrainingTime: '5:12 pm', Remarks: 'Fine' },
      { Id: 8, NcCount: 1, AssessorId: 'ZEDCC4640', AssessorRank: 'Lead Consultant', TrainingTopic: 'Plan A', TrainingDate: '2026-12-01', TrainingTime: '4:23 PM', Remarks: 'Ok' },
    ]);
    fixture.componentRef.setInput('planPhotos', [photo('Training Photo', 1, 'ZEDCC4640'), photo('Attendance Sheet', 1, 'ZEDCC4640'), photo('Training Photo', 1, 'ZEDCC4641')]);
    fixture.detectChanges();
  }

  beforeEach(() => TestBed.configureTestingModule({ imports: [MilestoneTrainings] }));

  it('lists the milestone trainings (ZED first, then the lead and co plan trainings) and opens the first', () => {
    render();
    expect(Array.from(el().querySelectorAll('[data-training]')).map((b) => b.getAttribute('data-training'))).toEqual(['zed-7', 'plan-8', 'plan-9']);
    expect(text(el().querySelector('[data-training-count]'))).toBe('✓ 3 trainings recorded');
    expect(el().querySelector<HTMLButtonElement>('[data-training-milestone="2"]')!.disabled).toBe(true);
    const det = el().querySelector('[data-training-detail="zed-7"]')!;
    expect(text(det.querySelector('[data-training-topic]'))).toBe('ZED basics');
    expect(text(det)).toContain('01 Dec 2026');
    // 2026-12-15 (approved mock-up): "✓ Recorded", the app time short, the remark without the "•".
    expect(text(det.querySelector('[data-training-recorded]'))).toBe('✓ Recorded');
    expect(text(det.querySelector('[data-training-recorded-at]'))).toBe('01 Dec, 4:06 PM');
    expect(text(det.querySelector('[data-training-remark] p'))).toBe('Okay');
    expect(det.querySelectorAll('[data-training-photo]').length).toBe(2);
    expect(det.querySelector('.pg-shade')).not.toBeNull();
    expect(det.querySelector('.mtr-edit')).toBeNull();
  });

  it('shows a plan training with its consultant role, its own photos and says what is missing', () => {
    render();
    el().querySelector<HTMLButtonElement>('[data-training="plan-9"]')!.click();
    fixture.detectChanges();
    const det = el().querySelector('[data-training-detail="plan-9"]')!;
    expect(text(det.querySelector('[data-training-role]'))).toBe('Co-consultant · ZEDCC4641');
    expect(det.querySelectorAll('[data-training-photo]').length).toBe(1);
    expect(text(det)).toContain('No attendance sheet');
  });

  it('offers Edit remark where the page allows it', () => {
    render(true);
    let edited: Record<string, unknown> | null = null;
    fixture.componentInstance.edit.subscribe((r) => (edited = r));
    el().querySelector<HTMLButtonElement>('.mtr-edit')!.click();
    expect(edited!['Id']).toBe(7);
  });
});
