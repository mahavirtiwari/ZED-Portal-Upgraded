import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MilestoneRejectionReasonsPage, MilestoneRejectionReasonsResponse } from './milestone-rejection-reasons';
import { ConfirmService } from '../confirm-dialog';

/** 2026-12-16 (the user): Admin → Milestone rejection reasons (the reasons a unit ticks when it rejects a handholding milestone). */
async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

const button = (root: ParentNode, text: string) =>
  [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;

describe('MilestoneRejectionReasonsPage', () => {
  let fixture: ComponentFixture<MilestoneRejectionReasonsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const url = '/api/staff/settings/milestone-rejection-reasons';

  const response = (customised = false): MilestoneRejectionReasonsResponse => ({
    reasons: [
      { id: 'activities-not-done', text: 'Activities in the plan were not carried out', active: true },
      { id: 'report-incorrect', text: 'The milestone report is incorrect or incomplete', active: true },
      { id: 'other', text: 'Other', active: false },
    ],
    customised,
  });

  async function reload(customised = false) {
    await settle(fixture);
    http.expectOne(url).flush(response(customised));
    await settle(fixture);
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [MilestoneRejectionReasonsPage], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(MilestoneRejectionReasonsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await reload();
  });

  afterEach(() => http.verify());

  it('lists the reasons in order with whether each is on, no agency columns or portal switch', () => {
    expect(el.querySelector('h3')!.textContent).toContain('Milestone rejection reasons');
    expect([...el.querySelectorAll('tbody tr')].map((r) => r.getAttribute('data-id'))).toEqual(['activities-not-done', 'report-incorrect', 'other']);
    expect(el.querySelector('tr[data-id="other"]')!.textContent).toContain('Off');
    const head = el.querySelector('thead')!.textContent!;
    expect(head).not.toContain('After rejection');
    expect(head).not.toContain('rating');
    expect(el.querySelector('zed-portal-switch')).toBeNull();
    expect(button(el, 'Reset to standard reasons').disabled).toBe(true);
  });

  it('adds a reason with a key made from its wording and refuses a semicolon', async () => {
    button(el, 'Add reason').click();
    await settle(fixture);
    const dialog = el.querySelector('[role=dialog]') as HTMLElement;
    expect(dialog.querySelector('#milestoneReasonAction')).toBeNull();
    const text = dialog.querySelector('#milestoneReasonText') as HTMLInputElement;
    text.value = 'Visit; not done';
    text.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(dialog.textContent).toContain('cannot contain a semicolon');
    text.value = 'Consultant did not visit';
    text.dispatchEvent(new Event('input'));
    await settle(fixture);
    button(dialog, 'Save').click();
    await settle(fixture);
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === url);
    expect(put.request.body.reasons[3]).toEqual({ id: 'consultant-did-not-visit', text: 'Consultant did not visit', active: true });
    put.flush({ message: 'Milestone rejection reasons saved.' });
    await reload(true);
    expect(el.querySelector('.alert-success')!.textContent).toContain('Milestone rejection reasons saved.');
  });

  it('moves a reason down and switches one off after confirming', async () => {
    (el.querySelector('tr[data-id="activities-not-done"] [aria-label="Move down"]') as HTMLButtonElement).click();
    await settle(fixture);
    const move = http.expectOne((r) => r.method === 'PUT' && r.url === url);
    expect(move.request.body.reasons.map((r: { id: string }) => r.id)).toEqual(['report-incorrect', 'activities-not-done', 'other']);
    move.flush({ message: 'Saved.' });
    await reload(true);

    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    (el.querySelector('[aria-label="Switch off The milestone report is incorrect or incomplete"]') as HTMLInputElement).click();
    await settle(fixture);
    expect(ask).toHaveBeenCalledWith(expect.objectContaining({ message: '"The milestone report is incorrect or incomplete" is no longer offered to the units.' }));
    const off = http.expectOne((r) => r.method === 'PUT' && r.url === url);
    expect(off.request.body.reasons[1]).toEqual(expect.objectContaining({ id: 'report-incorrect', active: false }));
    off.flush({ message: 'Saved.' });
    await reload(true);
  });
});
