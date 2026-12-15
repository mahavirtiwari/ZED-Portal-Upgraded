import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SentBack, SentBackNoteComponent, rowSentBack } from './sent-back-note';

@Component({
  imports: [SentBackNoteComponent],
  template: `<zed-sent-back-note [note]="note()" [compact]="compact()" />`,
})
class Host {
  readonly note = signal<SentBack | null>(null);
  readonly compact = signal(false);
}

/** 2026-12-14 (the user: the desktop assessor could not see the agency's comment when a case was sent back). */
describe('SentBackNote', () => {
  const note: SentBack = { at: '2026-12-14T10:30:00', by: 'Agency One (AGENCY1)', remarks: 'Recheck 2.3\nand the photos', fromRejection: false };

  it('shows nothing without a send back', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('[data-sent-back]')).toBeNull();
  });

  it('shows who sent the case back, when, and the remarks at the top of the page', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.note.set(note);
    await fixture.whenStable();
    const box = (fixture.nativeElement as HTMLElement).querySelector('[data-sent-back]')!;
    expect(box.classList).toContain('alert');
    expect(box.textContent).toContain('Sent back to the assessor');
    expect(box.textContent).toContain('By Agency One (AGENCY1)');
    expect(box.textContent).toContain('14 Dec 2026');
    expect(box.textContent).toContain('Recheck 2.3');

    fixture.componentInstance.note.set({ ...note, remarks: null, fromRejection: true });
    await fixture.whenStable();
    expect(box.textContent).toContain('from the rejection');
    expect(box.textContent).toContain('No remarks were entered.');
  });

  it('is one line under a list row', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.note.set(note);
    fixture.componentInstance.compact.set(true);
    await fixture.whenStable();
    const line = (fixture.nativeElement as HTMLElement).querySelector('[data-sent-back]')!;
    expect(line.classList).toContain('sbn-row');
    expect(line.textContent).toContain('Sent back by Agency One (AGENCY1)');
    expect(line.textContent).toContain('14 Dec 2026');
    expect(line.textContent).not.toContain('Recheck 2.3');
  });

  it('reads a list row', () => {
    expect(rowSentBack({ ZedId: 'Z1' })).toBeNull();
    expect(rowSentBack({ SentBackBy: 'Agency One (AGENCY1)', SentBackOn: '2026-12-14T10:30:00', SentBackRemarks: '', SentBackFromRejection: true }))
      .toEqual({ at: '2026-12-14T10:30:00', by: 'Agency One (AGENCY1)', remarks: null, fromRejection: true });
  });
});
