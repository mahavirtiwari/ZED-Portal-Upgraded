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
  template: `<zed-feedback-card [item]="item()" [canSkip]="canSkip()" (sent)="sent.push($event)" (skipped)="skips = skips + 1" />`,
})
class Host {
  item = signal<PendingFeedback>(ITEM);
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

  it('shows an older card as stars, reasons and a comment, and sends them as answers', async () => {
    const { fixture, el, host } = await render();
    expect(el.textContent).toContain('Assessment completed');
    expect(el.textContent).toContain('How was your assessment?');
    const submit = [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Submit feedback'))!;
    expect(submit.disabled).toBe(true);

    (el.querySelectorAll('[role=radio]')[3] as HTMLElement).click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Good');
    expect(el.querySelectorAll('.fb-star.on').length).toBe(4);
    (el.querySelectorAll('.fb-chip input')[1] as HTMLInputElement).click();
    const box = el.querySelector('textarea')!;
    box.value = '  Very helpful  ';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(submit.disabled).toBe(false);
    submit.click();
    fixture.detectChanges();

    expect(host.sent).toEqual([{ answers: { overall: 4, reasons: ['On time'], comment: 'Very helpful' } }]);
  });

  it("renders the step's form and waits for its required fields", async () => {
    const { fixture, el, host } = await render();
    host.item.set({
      ...ITEM,
      fields: [
        { key: 'on_time', label: 'Was the visit on time?', type: 'yesno', options: [], required: true },
        { key: 'best', label: 'What was best?', type: 'choice', options: ['Communication', 'Knowledge'], required: false },
        { key: 'stars', label: 'Overall', type: 'rating', options: [], required: false },
      ],
    });
    fixture.detectChanges();
    expect(el.textContent).toContain('Was the visit on time?');
    expect(el.textContent).toContain('(optional)');
    expect(el.querySelector('textarea')).toBeNull();
    const submit = [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Submit feedback'))!;

    (el.querySelectorAll('.fb-chip input')[3] as HTMLInputElement).click();   // "Knowledge"
    fixture.detectChanges();
    expect(submit.disabled).toBe(true);   // "on time" is required
    (el.querySelectorAll('.fb-chip input')[0] as HTMLInputElement).click();   // "Yes"
    fixture.detectChanges();
    expect(submit.disabled).toBe(false);
    submit.click();
    expect(host.sent).toEqual([{ answers: { best: 'Knowledge', on_time: 'Yes' } }]);
  });

  it('skips with "Not now", and hides it when skipping is not offered', async () => {
    const { fixture, el, host } = await render();
    [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Not now'))!.click();
    expect(host.skips).toBe(1);

    host.canSkip.set(false);
    fixture.detectChanges();
    expect([...el.querySelectorAll('button')].some((b) => b.textContent!.includes('Not now'))).toBe(false);
  });

  it("titles an added form by its name and its module's wording", async () => {
    const { fixture, el, host } = await render();
    host.item.set({ ...ITEM, step: 'form_2', name: 'Consultant visit', module: 'Handholding', level: 'GOLD', milestone: 2 });
    fixture.detectChanges();
    const title = el.querySelector('.fb-step')!.textContent!;
    expect(title).toContain('Consultant visit');
    expect(title).toContain('Milestone 2 of');
    expect(title).not.toContain('form_2');
  });
});
