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
    expect(el.querySelectorAll('.fc-star.on').length).toBe(4);
    expect(el.querySelector('.fc-star.picked')!.textContent).toContain('Good');
    (el.querySelectorAll('.fc-pill input')[1] as HTMLInputElement).click();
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

    expect(el.querySelector('[data-progress]')!.textContent).toContain('0 of 1 required questions answered');
    (el.querySelectorAll('.fc-pill input')[1] as HTMLInputElement).click();   // "Knowledge"
    fixture.detectChanges();
    expect(submit.disabled).toBe(true);   // "on time" is required
    const yes = el.querySelector('.fc-seg button') as HTMLButtonElement;   // "Yes"
    yes.click();
    fixture.detectChanges();
    expect(yes.classList.contains('on') && yes.classList.contains('Yes')).toBe(true);
    expect(el.querySelector('[data-progress]')!.textContent).toContain('1 of 1 required questions answered');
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
    const title = el.querySelector('.fc-title')!.textContent!;
    expect(title).toContain('Consultant visit');
    expect(title).toContain('Milestone 2');
    expect(title).not.toContain('form_2');
    expect(el.querySelector('.fb-mod')!.textContent).toContain('Handholding');
  });

  // 2026-12-22 (approved design): the stage it was asked at, required marks, the comment's counter; no head inside the side panel.
  it('names the stage it was asked at, marks required questions and counts the comment', async () => {
    const { fixture, el, host } = await render();
    host.item.set({ ...ITEM, level: 'Bronze', stageName: 'Submitted by the assessor', createdOn: '2026-12-01T05:00:00Z' });
    fixture.detectChanges();
    expect(el.querySelector('.fc-title')!.textContent).toContain('Bronze · Submitted by the assessor');
    expect(el.querySelector('.fc-sub')!.textContent).toContain('Assessment completed');
    expect(el.querySelector('.fc-sub')!.textContent).toContain('Asked on 01 Dec 2026');
    expect(el.querySelectorAll('.fc-req').length).toBe(2);   // the star rating and the "Required" note
    expect(el.textContent).toContain('Choose all that apply');
    const box = el.querySelector('textarea')!;
    box.value = 'Fine';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(el.querySelector('.fc-count')!.textContent).toContain('4 / 1000');
  });

  it('leaves the head to the side panel', async () => {
    await TestBed.configureTestingModule({ imports: [FeedbackCard] }).compileComponents();
    const fixture = TestBed.createComponent(FeedbackCard);
    fixture.componentRef.setInput('item', ITEM);
    fixture.componentRef.setInput('panel', true);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.fc-head')).toBeNull();
    expect(el.querySelector('.fc.panel')).not.toBeNull();
  });
});
