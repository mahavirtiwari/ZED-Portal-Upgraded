import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { MyFeedbackTicket } from './feedback-api';
import { MyFeedbackPage } from './my-feedback';

const TICKET: MyFeedbackTicket = {
  id: 4, ticketNo: 'FB-2026-000004', category: 'Complaint', subCategory: 'Payment', subject: 'Refund not received', message: 'Paid twice.',
  attachmentName: 'receipt.pdf', channel: 'Web', status: 'Resolved', openedOn: '2026-12-01T05:00:00', resolvedOn: '2026-12-02T05:00:00',
  replies: [{ reply: 'The refund was sent today.', repliedOn: '2026-12-02T05:00:00', status: 'Resolved' }],
};

describe('MyFeedbackPage', () => {
  let fixture: ComponentFixture<MyFeedbackPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const type = (selector: string, value: string) => {
    const box = el.querySelector(selector) as HTMLInputElement;
    box.value = value;
    box.dispatchEvent(new Event('input'));
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MyFeedbackPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(MyFeedbackPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne('/api/msme/feedback/tickets').flush([TICKET]);
    http.expectOne('/api/msme/feedback/categories').flush([{ id: 9, category: 'Complaint', name: 'Payment' }]);
    await settle();
  });

  afterEach(() => http.verify());

  it("lists the unit's tickets with their status and the team's replies", () => {
    expect(el.textContent).toContain('FB-2026-000004');
    expect(el.textContent).toContain('Complaint');
    expect(el.textContent).toContain('Refund not received');
    expect(el.textContent).toContain('Resolved');
    expect(el.querySelector('.tk-reply')!.textContent).toContain('The refund was sent today.');
    expect(el.querySelector('a[href="/api/msme/feedback/tickets/4/attachment"]')).not.toBeNull();
  });

  it('checks the form and sends a ticket with its sub-category', async () => {
    button('New feedback or complaint').click();
    await settle();
    // Feedback has no sub-category here; Complaint has one, so it must be chosen.
    expect(el.querySelector('#fbSub')).toBeNull();
    (el.querySelectorAll('input[name=category]')[2] as HTMLInputElement).dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelector('#fbSub')).not.toBeNull();
    button('Send').click();
    await settle();
    expect(el.textContent).toContain('Please choose a sub-category.');

    const sub = el.querySelector('#fbSub') as HTMLSelectElement;
    sub.value = sub.options[1].value;
    sub.dispatchEvent(new Event('change'));
    type('#fbSubject', 'Late reply');
    type('#fbMessage', 'Nobody called back.');
    await settle();
    button('Send').click();
    await settle();

    const post = http.expectOne('/api/msme/feedback/tickets');
    const form = post.request.body as FormData;
    expect(form.get('category')).toBe('Complaint');
    expect(form.get('categoryId')).toBe('9');
    expect(form.get('subject')).toBe('Late reply');
    expect(form.get('message')).toBe('Nobody called back.');
    post.flush({ message: 'Saved', id: 5, ticketNo: 'FB-2026-000005' });
    await settle();
    http.expectOne('/api/msme/feedback/tickets').flush([TICKET]);
    await settle();
    expect(el.textContent).toContain('Your ticket number is FB-2026-000005');
    expect(el.querySelector('#fbSubject')).toBeNull();
  });
});
