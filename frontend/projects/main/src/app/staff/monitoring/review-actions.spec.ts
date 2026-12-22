import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ReviewActionsBar } from './review-actions';
import { ReviewActions } from './review.api';

/**
 * 2026-12-22 (the user: "If any observation raised, the case could not be certified. Similarly ... Till the clearance of the case, it
 * could not be rejected"): the agency's Reject of a partial rejection is disabled, with the reason, while the ZED team's open major /
 * critical observations hold it (server: ReviewActions.RejectHeld); the server refuses the Reject itself as well.
 */
describe('ReviewActionsBar reject hold', () => {
  let fixture: ComponentFixture<ReviewActionsBar>;
  let el: HTMLElement;

  const actions = (more: Partial<ReviewActions>): ReviewActions =>
    ({ editRemarks: false, finalSubmit: false, sendBack: true, reject: true, any: true, ...more });

  async function create(a: ReviewActions) {
    await TestBed.configureTestingModule({
      imports: [ReviewActionsBar],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(ReviewActionsBar);
    fixture.componentRef.setInput('zedId', 'ZEDM000042');
    fixture.componentRef.setInput('certification', 'Bronze');
    fixture.componentRef.setInput('stage', 'site');
    fixture.componentRef.setInput('actions', a);
    fixture.detectChanges();
    el = fixture.nativeElement as HTMLElement;
  }

  const reject = () => el.querySelector<HTMLInputElement>('input.btn-outline-danger')!;

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('offers Reject when no observation holds it', async () => {
    await create(actions({ rejectHeld: 0 }));
    expect(reject().disabled).toBe(false);
    expect(el.querySelector('[data-reject-held]')).toBeNull();
    reject().click();
    fixture.detectChanges();
    expect(el.querySelector('#reviewRejectHeld')).toBeNull();
    expect(el.querySelector('[role="dialog"]')).not.toBeNull();
  });

  it('disables Reject with the reason while one observation holds it', async () => {
    await create(actions({ rejectHeld: 1 }));
    expect(reject().disabled).toBe(true);
    const line = el.querySelector('[data-reject-held]')!;
    expect(line.textContent).toContain('a major / critical ZED quality observation that is not closed yet');
    expect(line.textContent).toContain("It can't be rejected until the ZED team closes it.");
    expect(line.textContent).not.toContain('reply');
    expect(reject().getAttribute('aria-describedby')).toBe('reviewRejectHeld');
    // Send back stays available.
    expect(el.querySelector<HTMLInputElement>('input.btn-outline-primary')!.disabled).toBe(false);
    reject().click();
    fixture.detectChanges();
    expect(el.querySelector('[role="dialog"]')).toBeNull();
  });

  it('counts several holding observations', async () => {
    await create(actions({ rejectHeld: 3 }));
    expect(reject().disabled).toBe(true);
    expect(el.querySelector('[data-reject-held]')!.textContent).toContain('This case has 3 major / critical ZED quality observations that are not closed yet');
  });

  it('shows no line where Reject is not offered', async () => {
    await create(actions({ reject: false, rejectHeld: 2 }));
    expect(el.querySelector('input.btn-outline-danger')).toBeNull();
    expect(el.querySelector('[data-reject-held]')).toBeNull();
  });
});
