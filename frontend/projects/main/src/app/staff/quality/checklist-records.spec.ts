import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@zed/shared';
import { ChecklistRecords } from './checklist-records';
import { ChecklistRecord } from './quality.api';

const rec = (id: number, over: Partial<ChecklistRecord> = {}): ChecklistRecord => ({
  id, checklist: 'agency-qc', title: 'Agency quality check', stage: 'Site', round: null, role: 'Agency', byName: 'QCI',
  at: '2026-12-01T12:40:00', items: ['Parameters reviewed.', 'Photos checked.'], ...over,
});

// 2026-12-15 (the user, approved design): the "Submission confirmations" card, a timeline with the ticked items on expand.
describe('ChecklistRecords', () => {
  async function render(roleId: number, records: ChecklistRecord[] | null) {
    TestBed.configureTestingModule({
      imports: [ChecklistRecords],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }],
    });
    const fixture = TestBed.createComponent(ChecklistRecords);
    fixture.componentRef.setInput('zedId', 'ZEDM000022');
    fixture.componentRef.setInput('certification', 'Silver');
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    if (records) http.expectOne('/api/staff/submission-checklists/ZEDM000022/Silver').flush(records);
    await fixture.whenStable();
    fixture.detectChanges();
    http.verify();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('shows each confirmation as a timeline step: what, stage, who, role, when; the ticked items on expand', async () => {
    const { fixture, el } = await render(7, [
      rec(2),
      rec(1, { title: 'Assessor final submit', stage: 'Desktop', role: 'Desktop assessor', byName: 'Assessor 3', at: '2026-11-30T05:05:00', items: ['Only one.'] }),
    ]);
    expect(el.querySelector('.cr-top h3')!.textContent!.trim()).toBe('Submission confirmations');
    expect(el.querySelector('.cr-top small')!.textContent!.trim()).toBe('2 confirmations');
    const steps = [...el.querySelectorAll<HTMLElement>('[data-record]')];
    expect(steps.map((s) => s.getAttribute('data-record'))).toEqual(['2', '1']);
    const text = (s: HTMLElement, k: string) => s.querySelector(`[data-${k}]`)!.textContent!.trim();
    expect([text(steps[0], 'title'), text(steps[0], 'stage'), text(steps[0], 'who'), text(steps[0], 'role'), text(steps[0], 'at')])
      .toEqual(['Agency quality check', 'Site', 'QCI', 'Agency', '01 Dec 2026, 12:40 PM']);
    expect(steps[1].querySelector('[data-stage]')!.classList).toContain('desk');
    expect(steps[1].querySelector('.cr-tog')!.textContent).toContain('1 item ticked');
    expect(el.querySelector('.cr-items')).toBeNull();
    const toggle = steps[0].querySelector<HTMLButtonElement>('.cr-tog')!;
    expect(toggle.textContent).toContain('2 items ticked');
    toggle.click();
    fixture.detectChanges();
    expect([...steps[0].querySelectorAll('.cr-items li')].map((li) => li.textContent!.trim())).toEqual(['Parameters reviewed.', 'Photos checked.']);
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    // One step open at a time.
    steps[1].querySelector<HTMLButtonElement>('.cr-tog')!.click();
    fixture.detectChanges();
    expect(steps[0].querySelector('.cr-items')).toBeNull();
    expect(steps[1].querySelectorAll('.cr-items li').length).toBe(1);
  });

  it('shows nothing without confirmations, and does not ask for a login the API does not answer', async () => {
    expect((await render(7, [])).el.querySelector('[data-checklist-records]')).toBeNull();
    TestBed.resetTestingModule();
    expect((await render(1, null)).el.querySelector('[data-checklist-records]')).toBeNull();
  });
});
