import { TestBed } from '@angular/core/testing';
import { ToastHost, ToastService } from './toast';

describe('ToastService', () => {
  // 2026-12-07 (the same refusal shown twice, one under the other).
  it('shows a message once even when it is raised again', () => {
    const toasts = TestBed.inject(ToastService);
    toasts.error('Checkpoint 1: please choose the actions from the list.', null, 0);
    toasts.error('Checkpoint 1: please choose the actions from the list.', null, 0);
    toasts.success('Data Updated', null, 0);
    expect(toasts.toasts().map((t) => t.title)).toEqual(['Checkpoint 1: please choose the actions from the list.', 'Data Updated']);
  });

  // 2026-12-07 (the user: "Black color is not looking good"): a light card, the tone on its edge.
  it('renders an error as a light card marked as an error', () => {
    const fixture = TestBed.createComponent(ToastHost);
    TestBed.inject(ToastService).error('Final submit not possible', 'Please review.', 0);
    fixture.detectChanges();
    const card = (fixture.nativeElement as HTMLElement).querySelector('[data-tone="error"]')!;
    expect(card.classList).toContain('tt-error');
    expect(card.closest('[role="alert"]')).not.toBeNull();
    expect(card.textContent).toContain('Please review.');
  });
});
