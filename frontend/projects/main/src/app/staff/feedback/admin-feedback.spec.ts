import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AdminFeedbackPage, ResponseRow, StepRow, TicketListRow } from './admin-feedback';

const row = (id: number, step: string, stars: number | null, more: Partial<ResponseRow> = {}): ResponseRow => ({
  id, zedId: `ZED${id}`, unitName: `Unit ${id}`, stateName: 'Gujarat', stepKey: step, sourceSystem: 'main', level: 'BRONZE', milestone: null,
  schemeCode: null, topic: null, status: stars === null ? 'Pending' : 'Answered', createdOn: '2026-11-10T05:00:00', mailedOn: null, closedOn: null,
  stars, reasons: stars ? 'On time\nClear guidance' : null, comment: stars ? 'Good work' : null, channel: stars ? 'Web' : null,
  answeredOn: stars ? '2026-11-11T05:00:00' : null, subjects: 'AssessmentAgency|main|AG1|Quality Agency\nAssessor|main|AS1|Ravi Kumar', ...more,
});

const ticket = (id: number, status: string, more: Partial<TicketListRow> = {}): TicketListRow => ({
  id, ticketNo: `FB-2026-00000${id}`, zedId: `ZED${id}`, unitName: `Unit ${id}`, stateName: 'Gujarat', category: 'Complaint', categoryName: 'Payment',
  subject: `Subject ${id}`, channel: 'Web', status, ownerUserId: null, ownerName: null, openedOn: '2026-12-01T05:00:00', assignedOn: null,
  firstReplyOn: null, resolvedOn: null, updatedOn: null, replies: 0, ...more,
});

const step = (stepKey: string, enabled = true): StepRow => ({ stepKey, enabled, question: `Question of ${stepKey}`, reasons: 'A\nB', sortOrder: 1, updatedBy: null, updatedOn: null });

describe('AdminFeedbackPage', () => {
  let fixture: ComponentFixture<AdminFeedbackPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (text: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const tab = (text: string) => [...el.querySelectorAll('[role=tab]')].find((b) => b.textContent!.trim() === text) as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminFeedbackPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminFeedbackPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne('/api/staff/feedback/responses').flush({
      rows: [row(1, 'assessment', 5), row(2, 'assessment', 3), row(3, 'certificate', 4), row(4, 'certificate', null)], capped: false,
    });
    http.expectOne('/api/staff/feedback/responses/options').flush({
      states: ['Gujarat'], levels: ['BRONZE'], entities: [{ subjectKind: 'Assessor', subjectSystem: 'main', userId: 'AS1', userName: 'Ravi Kumar' }],
    });
    await settle();
  });

  afterEach(() => http.verify());

  it('lists the responses with who they are about, and the averages by step', () => {
    const body = el.querySelector('tbody')!.textContent!;
    expect(el.querySelectorAll('tbody tr').length).toBe(4);
    expect(body).toContain('ZED1');
    expect(body).toContain('Ravi Kumar');
    expect(body).toContain('Quality Agency');
    expect(body).toContain('On time');
    expect(body).toContain('Waiting');
    expect(el.querySelector('.fa-kpi-value')!.textContent!.trim()).toBe('4');
    const bars = [...el.querySelectorAll('.fa-trend')[0].querySelectorAll('.fa-bar-row')].map((r) => [...r.children].map((c) => c.textContent!.trim()).join(' | '));
    expect(bars).toEqual(['Assessment completed |  | 4 (2)', 'Certificate issued |  | 4 (1)']);
  });

  it('filters the responses on the server', async () => {
    const select = el.querySelector('select[name=fEntity]') as HTMLSelectElement;
    expect(select.options[1].textContent).toContain('Assessor: Ravi Kumar');
    select.value = select.options[1].value;
    select.dispatchEvent(new Event('change'));
    const stars = el.querySelector('select[name=fStars]') as HTMLSelectElement;
    stars.value = stars.options[1].value;
    stars.dispatchEvent(new Event('change'));
    await settle();
    button('Show').click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/feedback/responses');
    expect(req.request.params.get('entity')).toBe('main|AS1');
    expect(req.request.params.get('stars')).toBe('5');
    req.flush({ rows: [row(1, 'assessment', 5)], capped: true });
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.textContent).toContain('narrow the filters');
  });

  it('opens a ticket in the side panel, assigns it and replies', async () => {
    tab('Tickets').click();
    await settle();
    http.expectOne('/api/staff/feedback/tickets').flush([ticket(1, 'Open'), ticket(2, 'Resolved')]);
    await settle();
    http.expectOne('/api/staff/feedback/owners').flush([{ userId: 'CF1', userName: 'Citizen Desk', roleId: 11 }]);
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    button('Resolved', el.querySelector('.seg')!).click();
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    button('All', el.querySelector('.seg')!).click();
    await settle();

    button('Open', el.querySelectorAll('tbody tr')[0]).click();
    await settle();
    const detail = {
      ticket: { id: 1, ticketNo: 'FB-2026-000001', zedId: 'ZED1', category: 'Complaint', categoryName: 'Payment', subject: 'Subject 1', message: 'Paid twice',
        attachmentName: null, channel: 'Web', status: 'Open', ownerUserId: null, openedOn: '2026-12-01T05:00:00', assignedOn: null, firstReplyOn: null, resolvedOn: null },
      unit: { enterpriseName: 'Unit 1', emailId: 'unit1@example.com', mobileNo: '9876543210', stateName: 'Gujarat' },
      ownerName: null, replies: [],
    };
    http.expectOne('/api/staff/feedback/tickets/1').flush(detail);
    await settle();
    // 2026-12-03 (Ratings module): a complaint says who it is about (the "Complaints" measure of that login's rating).
    http.expectOne('/api/staff/ratings/admin/complaints/1').flush({
      ticketId: 1, type: 'AssessmentAgency', system: 'Main', id: 'AG1', options: [{ type: 'AssessmentAgency', system: 'Main', id: 'AG1', name: 'Agency One', fromUnit: true }],
    });
    await settle();
    const drawer = el.querySelector('zed-side-drawer') as HTMLElement;
    expect((drawer.querySelector('zed-complaint-about select') as HTMLSelectElement).value).toBe('AssessmentAgency|Main|AG1');
    expect(drawer.textContent).toContain('Paid twice');
    // Signed-in screens show the contacts in full.
    expect(drawer.textContent).toContain('unit1@example.com');
    expect(drawer.textContent).toContain('9876543210');

    const owner = drawer.querySelector('#fdOwner') as HTMLSelectElement;
    owner.value = owner.options[1].value;
    owner.dispatchEvent(new Event('change'));
    await settle();
    button('Assign', drawer).click();
    await settle();
    const assign = http.expectOne('/api/staff/feedback/tickets/1/owner');
    expect(assign.request.body).toEqual({ ownerUserId: 'CF1' });
    assign.flush({ message: 'Assigned' });
    await settle();
    http.expectOne('/api/staff/feedback/tickets').flush([ticket(1, 'InProgress', { ownerUserId: 'CF1', ownerName: 'Citizen Desk' }), ticket(2, 'Resolved')]);
    await settle();
    http.expectOne('/api/staff/feedback/tickets/1').flush({ ...detail, ticket: { ...detail.ticket, status: 'InProgress', ownerUserId: 'CF1' } });
    await settle();

    const reply = el.querySelector('#fdReply') as HTMLTextAreaElement;
    reply.value = 'Refund sent';
    reply.dispatchEvent(new Event('input'));
    const status = el.querySelector('#fdStatus') as HTMLSelectElement;
    status.value = 'Resolved';
    status.dispatchEvent(new Event('change'));
    await settle();
    button('Save', el.querySelector('zed-side-drawer')!).click();
    await settle();
    const update = http.expectOne('/api/staff/feedback/tickets/1/update');
    expect(update.request.body).toEqual({ status: 'Resolved', reply: 'Refund sent' });
    update.flush({ message: 'Reply sent' });
    await settle();
    http.expectOne('/api/staff/feedback/tickets').flush([ticket(1, 'Resolved'), ticket(2, 'Resolved')]);
    await settle();
    http.expectOne('/api/staff/feedback/tickets/1').flush({ ...detail, ticket: { ...detail.ticket, status: 'Resolved' } });
    await settle();
    expect(el.textContent).toContain('Reply sent');
  });

  it('switches a step off and edits its question and reasons', async () => {
    tab('Settings').click();
    await settle();
    const settings = { steps: [step('assessment'), step('certificate', false)], categories: [{ id: 1, category: 'Complaint', name: 'Payment', enabled: true, sortOrder: 1 }], linkDays: 30, maxLinkDays: 90 };
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();
    expect(el.textContent).toContain('Question of assessment');
    expect(el.textContent).toContain('Payment');

    (el.querySelectorAll('input[role=switch]')[0] as HTMLInputElement).click();
    await settle();
    const toggle = http.expectOne('/api/staff/feedback/settings/steps/assessment');
    expect(toggle.request.body).toEqual({ enabled: false, question: 'Question of assessment', reasons: ['A', 'B'] });
    toggle.flush({ message: 'Saved' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();

    button('Edit', el.querySelectorAll('tbody tr')[1]).click();
    await settle();
    const reasons = el.querySelector('#fsR') as HTMLTextAreaElement;
    reasons.value = 'Fast\n\n Friendly ';
    reasons.dispatchEvent(new Event('input'));
    await settle();
    button('Save', el.querySelector('zed-side-drawer')!).click();
    await settle();
    const save = http.expectOne('/api/staff/feedback/settings/steps/certificate');
    expect(save.request.body).toEqual({ enabled: false, question: 'Question of certificate', reasons: ['Fast', 'Friendly'] });
    save.flush({ message: 'Saved' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();
    expect(el.querySelector('zed-side-drawer')).toBeNull();
  });
});
