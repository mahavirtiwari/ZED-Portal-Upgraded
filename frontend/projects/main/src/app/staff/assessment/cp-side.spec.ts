import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { CheckpointValue } from './checkpoint-dialog';
import { CpEvidence, CpSide } from './cp-card';

@Component({
  imports: [CpSide],
  template: `<zed-cp-side [side]="side()" [value]="value()" [actions]="['Write the policy']" [stored]="[]" [editable]="editable()" [track]="track()"
    [app]="app()" [evidence]="evidence()" />`,
})
class Host {
  readonly side = signal<'desktop' | 'site'>('desktop');
  readonly value = signal<CheckpointValue | null>(null);
  readonly editable = signal(true);
  readonly track = signal(true);
  readonly app = signal<CheckpointValue | null>(null);
  readonly evidence = signal<CpEvidence[]>([]);
}

/** 2026-12-19 (the user, approved assessor pages design): the assessor's own part of a checkpoint. */
describe('CpSide on the assessor pages', () => {
  async function start(set: (h: Host) => void) {
    const fixture = TestBed.createComponent(Host);
    set(fixture.componentInstance);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }
  const doc = (name: string, opened: boolean): CpEvidence => ({ name, detail: 'Uploaded Dec 12', url: '/f/' + name + '.pdf', photo: false, opened });

  it('marks each document Opened or Not opened yet and asks to open every one first', async () => {
    const { el } = await start((h) => h.evidence.set([doc('Chart', true), doc('Record', false)]));
    expect([...el.querySelectorAll('[data-opened]')].map((x) => x.textContent!.trim())).toEqual(['Opened', 'Not opened yet']);
    expect(el.querySelectorAll('a.cpk-view').length).toBe(2);
    expect(el.querySelector('[data-open-first]')!.textContent!.trim()).toBe('Open every document before answering.');
    expect(el.querySelectorAll('.cpr-lab')[1].textContent!.trim()).toBe('Answer');
  });

  // 2026-12-30 (rule 56, the user: "If there are 10 evidences, he has to open all, then only conformance marking will be visible").
  it('shows Yes / Partial / No only once every document is opened, and at once without documents', async () => {
    const { fixture, el } = await start((h) => h.evidence.set([doc('Chart', true), doc('Record', false)]));
    const answers = () => [...el.querySelectorAll('.cpk-opt')].map((b) => b.textContent!.trim());
    expect(answers()).toEqual([]);
    expect(el.querySelector('[data-not-answered]')).not.toBeNull();
    fixture.componentInstance.evidence.set([doc('Chart', true), doc('Record', true)]);
    fixture.detectChanges();
    expect(answers()).toEqual(['Yes', 'Partial', 'No']);
    expect(el.querySelector('[data-open-first]')).toBeNull();
    fixture.componentInstance.evidence.set([]);
    fixture.detectChanges();
    expect(answers()).toEqual(['Yes', 'Partial', 'No']);
  });

  it('shows no Opened chips or note off the assessor page', async () => {
    const { el } = await start((h) => { h.track.set(false); h.editable.set(false); h.evidence.set([doc('Record', false)]); });
    expect(el.querySelector('[data-opened]')).toBeNull();
    expect(el.querySelector('[data-open-first]')).toBeNull();
  });

  it('says Saved for a stored Yes, with no actions needed, and counts the remark', async () => {
    const { el } = await start((h) => h.value.set('Yes'));
    expect(el.querySelector('[data-save-state]')!.textContent!.trim()).toBe('Saved');
    expect(el.querySelector('[data-no-actions]')!.textContent!.trim()).toBe('Not needed for Yes');
    expect(el.querySelector('[data-remark-count]')!.textContent!.trim()).toBe('0 / 1000');
  });

  it('says Not saved while a No waits for its actions', async () => {
    const { fixture, el } = await start((h) => h.value.set('Yes'));
    el.querySelector<HTMLButtonElement>('[data-answer="No"]')!.click();
    fixture.detectChanges();
    expect(el.querySelector('[data-save-state]')!.textContent!.trim()).toBe('Not saved');
    expect(el.querySelector('[data-actions-box] .cpk-hint')!.textContent!.trim()).toBe('Shown for Partial or No. Tick what the unit must do.');
  });

  it('shows the ZED SA app lock under the buttons', async () => {
    const { el } = await start((h) => { h.side.set('site'); h.track.set(false); h.value.set('No'); h.app.set('No'); });
    expect(el.querySelector('[data-app-lock]')!.textContent!.trim()).toBe('ZED SA app answer: No. It cannot be changed to Yes here.');
    expect(el.querySelector<HTMLButtonElement>('[data-answer="Yes"]')!.disabled).toBe(true);
  });
});
