import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Checkpoint } from './checkpoint-dialog';
import { CpCard, CpEvidence, CpSide, CpStep } from './cp-card';
import { ncHistory, ncReplyFiles, ncReplyPhotos, ncViewedKeys, withViews } from './nc-card';

@Component({
  imports: [CpSide],
  template: `<zed-cp-side side="site" tone="nc" [value]="null" [actions]="['Display the policy']" [stored]="[]" [editable]="editable()" [gate]="gate()"
    [evidence]="evidence()" (seen)="seen.push($event)" (open)="opened.push($event)" />`,
})
class SideHost {
  readonly editable = signal(true);
  readonly gate = signal(true);
  readonly evidence = signal<CpEvidence[]>([]);
  readonly seen: CpEvidence[] = [];
  readonly opened: string[] = [];
}

@Component({
  imports: [CpCard],
  template: `<zed-cp-card [cp]="cp" no="1.1.2" text="Responsibilities are communicated" [history]="history()" />`,
})
class CardHost {
  readonly cp: Checkpoint = {
    id: 1, requirementId: 11, optionCode: '2', text: 'Responsibilities are communicated', actions: [], evidences: [], desktop: null, site: null,
    baseline: null, review1: null, review2: null,
  };
  readonly history = signal<CpStep[]>([]);
}

/**
 * 2026-12-22 (the user, approved design nc-review-view-first-design.html; then: "In a particular checkpoint, till all evidences are
 * not being opened, their respective conformance level should not be visible"): an NC round's conformance opens only after every
 * file of the checkpoint's reply was opened, and the answer history is a "Conformance by round" box.
 */
describe('NC review: view the reply first', () => {
  async function side(set: (h: SideHost) => void) {
    const fixture = TestBed.createComponent(SideHost);
    set(fixture.componentInstance);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, host: fixture.componentInstance, el: fixture.nativeElement as HTMLElement };
  }
  const photo = (id: number, viewed: boolean): CpEvidence => ({ name: 'Photo ' + id, detail: '', url: '/p/' + id + '.jpg', photo: true, view: { kind: 'photo', id }, viewed });
  const doc = (id: number, viewed: boolean): CpEvidence => ({ name: 'NC3', detail: 'Sent 21 Dec 2026', url: '/f/' + id + '.pdf', photo: false, view: { kind: 'evidence', id }, viewed });
  const buttons = (el: HTMLElement) => [...el.querySelectorAll<HTMLButtonElement>('[data-answer]')];

  it('keeps Yes / Partial / No locked while 1 of 3 files is opened, with the count under them', async () => {
    const { el } = await side((h) => h.evidence.set([doc(71, true), photo(81, false), photo(82, false)]));
    expect(buttons(el).map((b) => b.disabled)).toEqual([true, true, true]);
    expect(el.querySelector('[data-view-lock]')!.textContent!.trim()).toBe('Open all evidences to answer conformance (1 of 3 opened)');
    expect(el.querySelector('[data-view-lock] svg')).not.toBeNull();
    expect(el.querySelectorAll('[data-viewed]').length).toBe(1);
  });

  it('unlocks once all 3 files are opened, each with its Viewed chip', async () => {
    const { el } = await side((h) => h.evidence.set([doc(71, true), photo(81, true), photo(82, true)]));
    expect(buttons(el).map((b) => b.disabled)).toEqual([false, false, false]);
    expect(el.querySelector('[data-view-lock]')).toBeNull();
    expect([...el.querySelectorAll('[data-viewed]')].map((x) => x.textContent!.trim())).toEqual(['Viewed', 'Viewed', 'Viewed']);
  });

  it('asks to view the reply when it has one file, and opening it reports it once', async () => {
    const { fixture, host, el } = await side((h) => h.evidence.set([photo(81, false)]));
    expect(el.querySelector('[data-view-lock]')!.textContent!.trim()).toBe("View the unit's reply first to answer conformance.");
    el.querySelector<HTMLButtonElement>('.cpk-view')!.click();
    expect(host.opened).toEqual(['/p/81.jpg']);
    expect(host.seen.map((e) => e.view)).toEqual([{ kind: 'photo', id: 81 }]);
    host.evidence.set([photo(81, true)]);
    fixture.detectChanges();
    expect(buttons(el).every((b) => !b.disabled)).toBe(true);
    el.querySelector<HTMLButtonElement>('.cpk-view')!.click();
    expect(host.seen.length).toBe(1);
  });

  it('does not lock a text-only reply, nor the read-only view of others', async () => {
    const text = await side((h) => h.evidence.set([]));
    expect(buttons(text.el).every((b) => !b.disabled)).toBe(true);
    expect(text.el.querySelector('[data-view-lock]')).toBeNull();
    const agency = await side((h) => { h.gate.set(false); h.editable.set(false); h.evidence.set([photo(81, false)]); });
    expect(agency.el.querySelector('[data-view-lock]')).toBeNull();
    expect(agency.el.querySelector('[data-viewed]')).toBeNull();
  });

  it('marks the reply files of the round under review with their keys and what was opened', () => {
    const files = ncReplyFiles([{ Id: 71, NcCount: 3, FileUrl: '/f/71.pdf', EvidenceName: 'NC3' }, { Id: 70, NcCount: 2, FileUrl: '/f/70.pdf' }], false, 3);
    expect(files.map((f) => f.view ?? null)).toEqual([{ kind: 'evidence', id: 71 }, null]);
    const photos = ncReplyPhotos({ ncCount: 3, sectionCode: '1', requirementCode: '1', optionCode: '2', comment: null, repliedOn: null,
      photos: [{ id: 81, url: '/p/81.jpg', takenAt: null, latitude: null, longitude: null }] }, null);
    const opened = ncViewedKeys({ evidences: [71], photos: [] });
    expect(withViews([...photos, ...files], opened).map((f) => [f.name, f.viewed ?? null])).toEqual([['Photo 1', false], ['NC3', true], ['File sent by the unit', null]]);
  });

  it('lists the rounds one per row with a dot, an equal chip and "now" on the round under review', async () => {
    const steps = ncHistory(true, 'Partial', [
      { round: 1, value: 'No', phase: 'done', current: false },
      { round: 2, value: null, phase: 'review', current: true },
    ]);
    expect(steps.map((s) => [s.label, s.value, s.v, !!s.now])).toEqual([
      ['Site assessment', 'Partial', 'partial', false], ['NC 1', 'No', 'no', false], ['NC 2', 'To review', 'wait', true],
    ]);
    expect(ncHistory(false, 'No', [{ round: 1, value: null, phase: 'waiting', current: true }]).map((s) => s.label + ':' + s.value)).toEqual(['Desktop assessment:No', 'NC 1:Waiting']);

    const fixture = TestBed.createComponent(CardHost);
    fixture.componentInstance.history.set(steps);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const box = el.querySelector('[data-cp-history]')!;
    expect(box.querySelector('.cpk-trail-h')!.textContent!.trim()).toBe('Conformance by round');
    const rows = [...box.querySelectorAll('[data-cp-step]')];
    expect(rows.map((r) => [r.querySelector('[data-step-name]')!.textContent!.trim(), r.querySelector('[data-step-value]')!.textContent!.trim()])).toEqual([
      ['Site assessment', 'Partial'], ['NC 1', 'No'], ['NC 2 · now', 'To review'],
    ]);
    expect(rows.map((r) => r.querySelector('.cpk-dot')!.getAttribute('data-v'))).toEqual(['partial', 'no', 'wait']);
    expect(rows[2].classList.contains('cpk-now')).toBe(true);
    expect(box.textContent).not.toContain('→');
    expect(box.textContent).not.toContain('…');
  });
});
