import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CheckpointValue } from './checkpoint-dialog';
import { CheckpointAnswerRow, CheckpointAnswerSave } from './cp-answer';

@Component({
  imports: [CheckpointAnswerRow],
  template: `<div style="display: grid"><zed-cp-answer [value]="value()" [actions]="['Train the staff']" [stored]="['Train the staff']" [editable]="true" [app]="app()" (save)="saved.set($event)" /></div>`,
})
class Host {
  readonly value = signal<CheckpointValue | null>('No');
  readonly app = signal<CheckpointValue | null>(null);
  readonly saved = signal<CheckpointAnswerSave | null>(null);
}

/** 2026-12-04 (the product owner: "In case if partial or no selected he can not make it yes"): the ZED SA app's answer as the reference. */
describe('CheckpointAnswerRow and the ZED SA app answer', () => {
  let fixture: ComponentFixture<Host>;
  let el: HTMLElement;

  async function start(value: CheckpointValue | null, app: CheckpointValue | null) {
    fixture = TestBed.createComponent(Host);
    fixture.componentInstance.value.set(value);
    fixture.componentInstance.app.set(app);
    el = fixture.nativeElement;
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (v: CheckpointValue) => el.querySelector<HTMLButtonElement>(`button[data-answer="${v}"]`)!;
  const note = () => el.querySelector('[data-app-locked]')?.textContent?.trim() ?? '';

  beforeEach(() => TestBed.configureTestingModule({ imports: [Host] }).compileComponents());

  it('keeps Yes disabled with the reason where the app answered No or Partial; Partial and No stay open', async () => {
    for (const app of ['No', 'Partial'] as const) {
      await start('No', app);
      expect(button('Yes').disabled).toBe(true);
      expect(button('Yes').title).toBe(`ZED SA app answer: ${app}. It cannot be changed to Yes here.`);
      expect(note()).toBe(`ZED SA app answer: ${app}. It cannot be changed to Yes here.`);
      expect(button('Partial').disabled).toBe(false);
      expect(button('No').disabled).toBe(false);
      button('Yes').click();
      fixture.detectChanges();
      expect(fixture.componentInstance.saved()).toBeNull();
    }
    // Partial from No keeps the ticked actions and saves at once.
    button('Partial').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'Partial', actions: ['Train the staff'], remarks: null });
  });

  // 2026-12-15 (the user: "I want to add remarks. But not able to do so as assessor").
  it('takes a remark with ticked actions and with Yes, and keeps it when the answer changes', async () => {
    await start('No', null);
    const box = () => el.querySelector('[data-remark-box]')!;
    expect(box().textContent).toContain('Remarks (optional)');
    const ta = box().querySelector('textarea')!;
    ta.value = 'Chart seen, not signed';
    ta.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    el.querySelector<HTMLButtonElement>('[data-save-remark]')!.click();
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'No', actions: ['Train the staff'], remarks: 'Chart seen, not signed' });
    button('Yes').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'Yes', actions: [], remarks: 'Chart seen, not signed' });
  });

  it('lets an app Yes, lowered on the web, be raised back to Yes', async () => {
    await start('No', 'Yes');
    expect(button('Yes').disabled).toBe(false);
    expect(note()).toBe('');
    button('Yes').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'Yes', actions: [], remarks: null });
  });

  it('is not restricted without an app answer (remote assessment)', async () => {
    await start('No', null);
    expect(button('Yes').disabled).toBe(false);
    expect(el.querySelector('[data-app-locked]')).toBeNull();
  });
});
