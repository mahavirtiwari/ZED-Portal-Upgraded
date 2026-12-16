import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { MilestoneDecisionPage } from './milestone-decision';
import { MilestoneView } from './handholding.api';

const API = '/api/msme/handholding';

function view(overrides: Partial<MilestoneView> = {}): MilestoneView {
  return {
    certification: 'Gold', levelName: 'Gold', milestone: 2, milestoneName: 'Implementation & Progress Review 1', waiting: true,
    otpEmail: 'contact@acme.test', maxRemarks: 1000,
    reasons: [{ id: 'plan', text: 'Plan not followed', active: true }, { id: 'other', text: 'Other', active: true }],
    ...overrides,
  };
}

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

/** 2026-12-16 (the user): the OTP screen to accept or reject a handholding milestone. */
describe('MilestoneDecisionPage', () => {
  let fixture: ComponentFixture<MilestoneDecisionPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  let router: Router;
  const settled = () => settle(fixture);
  const q = <T extends HTMLElement>(s: string) => el.querySelector(s) as T;

  async function open(action: 'accept' | 'reject', data: MilestoneView = view()) {
    fixture = TestBed.createComponent(MilestoneDecisionPage);
    fixture.componentRef.setInput('certification', 'gold');
    fixture.componentRef.setInput('milestone', '2');
    fixture.componentRef.setInput('action', action);
    el = fixture.nativeElement;
    await settled();
    http.expectOne(`${API}/milestone/Gold/2`).flush(data);
    await settled();
  }

  async function sendOtp(action: 'accept' | 'reject') {
    q<HTMLButtonElement>('[data-send-otp]').click();
    await settled();
    const req = http.expectOne(`${API}/milestone-otp`);
    expect(req.request.body).toEqual({ certification: 'Gold', milestone: 2, action });
    req.flush({ message: 'OTP sent to contact@acme.test.', sentTo: 'contact@acme.test' });
    await settled();
  }

  async function typeOtp(value: string) {
    const input = q<HTMLInputElement>('#mdOtp');
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settled();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MilestoneDecisionPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  it('accepts only after the declaration and the OTP mailed to the contact e-mail', async () => {
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    await open('accept');
    expect(el.querySelector('h1, h2, h3')!.textContent).toContain('Accept milestone 2');
    expect(el.textContent).toContain('Gold Handholding Support · Milestone 2: Implementation & Progress Review 1');
    expect(q('[data-otp-email]').textContent).toContain('contact@acme.test');
    expect(el.querySelector('[data-key="msme.handholding.acceptMilestone.checkbox"]')).not.toBeNull();
    expect(el.querySelector('[data-reason]')).toBeNull();

    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    expect(q('[data-problem]').textContent).toContain('Please tick the declaration');
    q<HTMLInputElement>('input[name="isAccepted"]').click();
    await settled();
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    expect(q('[data-problem]').textContent).toContain('Please send the OTP');

    await sendOtp('accept');
    expect(el.textContent).toContain('OTP sent to contact@acme.test');
    expect(q('[data-send-otp]').textContent).toContain('Resend OTP');
    await typeOtp('12345');
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    expect(q('[data-problem]').textContent).toContain('6-digit OTP');
    await typeOtp('123456');
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    const req = http.expectOne(`${API}/accept-milestone`);
    expect(req.request.body).toEqual({ certification: 'Gold', milestone: 2, otp: '123456' });
    req.flush({ message: 'Milestone 2 accepted. Please pay for Milestone 3 to start it.', next: 'Pay', nextMilestone: 3 });
    await settled();
    expect(navigate).toHaveBeenCalledWith(['/msme/handholding', 'Gold', 'payment']);
  });

  it('shows the server\'s answer to a wrong OTP and the outcome once accepted', async () => {
    await open('accept');
    q<HTMLInputElement>('input[name="isAccepted"]').click();
    await sendOtp('accept');
    await typeOtp('000000');
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    http.expectOne(`${API}/accept-milestone`).flush({ title: 'Invalid OTP.' }, { status: 400, statusText: 'Bad Request' });
    await settled();
    expect(q('[data-error]').textContent).toContain('Invalid OTP.');
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    http.expectOne(`${API}/accept-milestone`).flush({ message: 'Milestone 2 accepted. Milestone 3 has started.', next: 'Started', nextMilestone: 3 });
    await settled();
    expect(q('[data-done]').textContent).toContain('Milestone 3 has started');
  });

  it('rejects with the ticked reasons, a remark and the OTP', async () => {
    await open('reject');
    expect(el.querySelector('h1, h2, h3')!.textContent).toContain('Reject milestone 2');
    expect([...el.querySelectorAll('[data-reason]')].map((r) => r.textContent!.trim())).toEqual(['Plan not followed', 'Other']);
    await sendOtp('reject');
    await typeOtp('654321');
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    expect(q('[data-problem]').textContent).toContain('tick at least one reason');

    q<HTMLInputElement>('[data-reason="other"] input').click();
    q<HTMLInputElement>('[data-reason="plan"] input').click();
    await settled();
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    expect(q('[data-problem]').textContent).toContain('enter your remark');
    const remark = q<HTMLTextAreaElement>('#mdRemarks');
    remark.value = 'Work not done';
    remark.dispatchEvent(new Event('input'));
    await settled();
    expect(el.textContent).toContain('13 of 1000 characters');
    q<HTMLButtonElement>('[data-submit]').click();
    await settled();
    const req = http.expectOne(`${API}/reject-milestone`);
    expect(req.request.body).toEqual({ certification: 'Gold', milestone: 2, reasonIds: ['plan', 'other'], remarks: 'Work not done', otp: '654321' });
    req.flush({ message: 'Milestone 2 rejected. It has gone back to your Consultant Organisation with your reasons and remark.' });
    await settled();
    expect(q('[data-done]').textContent).toContain('gone back to your Consultant Organisation');
  });

  it('says so when the milestone is not waiting for the unit', async () => {
    await open('reject', view({ waiting: false }));
    expect(q('[data-not-waiting]').textContent).toContain('Milestone 2 is not waiting for your acceptance.');
    expect(el.querySelector('[data-submit]')).toBeNull();
  });
});
