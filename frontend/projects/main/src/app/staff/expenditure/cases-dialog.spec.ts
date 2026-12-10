import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ExpenditureCasesDialog } from './cases-dialog';

describe('ExpenditureCasesDialog', () => {
  async function open(cases: unknown[]) {
    await TestBed.configureTestingModule({
      imports: [ExpenditureCasesDialog],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    const fixture = TestBed.createComponent(ExpenditureCasesDialog);
    fixture.componentRef.setInput('filter', { partyId: 'ZEDCO0207', level: 'Bronze' });
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne((r) => r.url === '/api/staff/expenditure/cases').flush(cases);
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, el: fixture.nativeElement as HTMLElement };
  }

  const kase = (zedId: string, milestone: number) =>
    ({ zedId, unitName: zedId, state: 'GUJARAT', level: 'Bronze', kind: 'Milestone', milestone, countedOn: '2026-10-04', rate: 1500 });

  it('2026-12-10: milestone cases can be narrowed to one milestone', async () => {
    const { fixture, http, el } = await open([kase('ZEDMSME000001', 1), kase('ZEDMSME000002', 2), kase('ZEDMSME000003', 2)]);
    expect(el.querySelectorAll('tbody tr').length).toBe(3);
    const select = el.querySelector('#xcMilestone') as HTMLSelectElement;
    select.value = '2';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const rows = [...el.querySelectorAll('tbody tr')].map((r) => r.textContent!);
    expect(rows.length).toBe(2);
    expect(rows.every((r) => !r.includes('ZEDMSME000001'))).toBe(true);
    http.verify();
  });

  it('assessment cases have no milestone filter', async () => {
    const { http, el } = await open([{ ...kase('ZEDMSME000001', 1), kind: 'Rejected', milestone: null }]);
    expect(el.querySelector('#xcMilestone')).toBeNull();
    http.verify();
  });
});
