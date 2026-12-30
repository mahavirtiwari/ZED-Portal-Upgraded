import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CheckpointValue, YesNeeds, yesMissing } from './checkpoint-dialog';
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

@Component({
  imports: [CheckpointAnswerRow],
  template: `<zed-cp-answer [value]="value()" [actions]="['Train the staff']" [stored]="[]" [remarks]="remarks()" [editable]="true" [needs]="needs()" [evidences]="evidences()" (save)="saved.set($event)" />`,
})
class RuleHost {
  readonly value = signal<CheckpointValue | null>(null);
  readonly remarks = signal<string | null>(null);
  readonly needs = signal<YesNeeds | null>({ remark: true, picture: true, ncRound: false, pictures: 0 });
  readonly evidences = signal([{ id: 81, name: 'Safety policy', mandatory: true, uploaded: true, verified: 'Yes', captured: false }]);
  readonly saved = signal<CheckpointAnswerSave | null>(null);
}

/** 2026-12-30 (rule 59, the user): a Yes at the final stage needs its evidence and a remark in points. */
describe('CheckpointAnswerRow: what a Yes needs', () => {
  let fixture: ComponentFixture<RuleHost>;
  let el: HTMLElement;
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const note = () => el.querySelector('[data-yes-note]')?.textContent?.trim() ?? '';
  const saveButton = () => el.querySelector<HTMLButtonElement>('[data-save-remark]')!;
  const click = async (v: CheckpointValue) => {
    el.querySelector<HTMLButtonElement>(`button[data-answer="${v}"]`)!.click();
    await settle();
  };
  const type = async (text: string) => {
    const ta = el.querySelector('textarea')!;
    ta.value = text;
    ta.dispatchEvent(new Event('input'));
    await settle();
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [RuleHost] }).compileComponents();
    fixture = TestBed.createComponent(RuleHost);
    el = fixture.nativeElement;
    await settle();
  });

  it('says what is missing and saves only with the picture and a remark, as points', async () => {
    await click('Yes');
    expect(fixture.componentInstance.saved()).toBeNull();
    expect(note()).toBe('To save Yes: add a picture for Safety policy and write at least one remark.');
    expect(saveButton().disabled).toBe(true);
    await type('Policy seen at the gate\nSigned by the owner');
    expect(el.querySelector('textarea')!.value).toBe('• Policy seen at the gate\n• Signed by the owner');
    expect(note()).toBe('To save Yes: add a picture for Safety policy.');
    expect(saveButton().disabled).toBe(true);
    fixture.componentInstance.evidences.update((l) => l.map((e) => ({ ...e, captured: true })));
    await settle();
    expect(note()).toBe('');
    saveButton().click();
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'Yes', actions: [], remarks: 'Policy seen at the gate\nSigned by the owner' });
  });

  it('a bullet alone is no remark', async () => {
    fixture.componentInstance.evidences.update((l) => l.map((e) => ({ ...e, captured: true })));
    await click('Yes');
    await type('• ');
    expect(note()).toBe('To save Yes: write at least one remark.');
    expect(saveButton().disabled).toBe(true);
  });

  it('No needs its actions only and saves as before', async () => {
    await click('No');
    expect(fixture.componentInstance.saved()).toBeNull();
    el.querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
    await settle();
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'No', actions: ['Train the staff'], remarks: null });
  });

  it('a case paid before the rule saves Yes at the click', async () => {
    fixture.componentInstance.needs.set(null);
    await settle();
    await click('Yes');
    expect(fixture.componentInstance.saved()).toEqual({ answer: 'Yes', actions: [], remarks: null });
  });

  it('names what is missing for each kind of case', () => {
    const e = (mandatory: boolean, captured: boolean) => ({ id: 1, name: 'Policy', mandatory, uploaded: true, verified: null, captured });
    const n = (more: Partial<YesNeeds> = {}): YesNeeds => ({ remark: true, picture: true, ncRound: false, pictures: 0, ...more });
    expect(yesMissing({ evidences: [], yesNeeds: n() })).toEqual({ names: [], kind: 'any' });
    expect(yesMissing({ evidences: [], yesNeeds: n({ pictures: 1 }) })).toBeNull();
    expect(yesMissing({ evidences: [e(true, false)], yesNeeds: n({ pictures: 1 }) })).toEqual({ names: ['Policy'], kind: 'names' });
    expect(yesMissing({ evidences: [e(false, false)], yesNeeds: n() })).toBeNull();   // rule 63: optional only, no picture
    expect(yesMissing({ evidences: [e(true, false)], yesNeeds: n({ ncRound: true }) })).toEqual({ names: [], kind: 'reply' });
    expect(yesMissing({ evidences: [e(true, false)], yesNeeds: n({ ncRound: true, pictures: 1 }) })).toBeNull();
    expect(yesMissing({ evidences: [e(true, false)], yesNeeds: n({ picture: false }) })).toBeNull();
    expect(yesMissing({ evidences: [e(true, false)] })).toBeNull();
  });
});
