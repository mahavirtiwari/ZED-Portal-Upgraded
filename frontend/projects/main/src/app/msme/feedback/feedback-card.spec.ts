import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FeedbackAnswer, PendingFeedback } from './feedback-api';
import { FeedbackCard } from './feedback-card';

const ITEM: PendingFeedback = {
  id: 7, step: 'assessment', level: 'BRONZE', milestone: null, schemeCode: null, topic: null,
  question: 'How was your assessment?', reasons: ['Clear guidance', 'On time'], createdOn: '2026-12-01T05:00:00', status: 'Pending',
};

@Component({
  imports: [FeedbackCard],
  template: `<zed-feedback-card [item]="item" [canSkip]="canSkip()" (sent)="sent.push($event)" (skipped)="skips = skips + 1" />`,
})
class Host {
  item = ITEM;
  canSkip = signal(true);
  sent: FeedbackAnswer[] = [];
  skips = 0;
}

describe('FeedbackCard', () => {
  async function render() {
    await TestBed.configureTestingModule({ imports: [Host] }).compileComponents();
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, el: fixture.nativeElement as HTMLElement, host: fixture.componentInstance };
  }

  it('shows the step, the question and the reasons, and sends the stars, ticks and comment', async () => {
    const { fixture, el, host } = await render();
    expect(el.textContent).toContain('Assessment completed');
    expect(el.textContent).toContain('How was your assessment?');
    const submit = [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Submit feedback'))!;
    expect(submit.disabled).toBe(true);

    (el.querySelectorAll('[role=radio]')[3] as HTMLElement).click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Good');
    expect(el.querySelectorAll('.fb-star.on').length).toBe(4);
    (el.querySelectorAll('.fb-reason input')[1] as HTMLInputElement).click();
    const box = el.querySelector('textarea')!;
    box.value = '  Very helpful  ';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(submit.disabled).toBe(false);
    submit.click();
    fixture.detectChanges();

    expect(host.sent).toEqual([{ stars: 4, reasons: ['On time'], comment: 'Very helpful' }]);
  });

  it('skips with "Not now", and hides it when skipping is not offered', async () => {
    const { fixture, el, host } = await render();
    [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Not now'))!.click();
    expect(host.skips).toBe(1);

    host.canSkip.set(false);
    fixture.detectChanges();
    expect([...el.querySelectorAll('button')].some((b) => b.textContent!.includes('Not now'))).toBe(false);
  });
});
