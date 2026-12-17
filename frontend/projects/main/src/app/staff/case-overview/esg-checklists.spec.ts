import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { EsgChecklists, EsgList } from './esg-checklists';

@Component({
  imports: [EsgChecklists],
  template: `<zed-esg-checklists [lists]="lists" [summary]="summary()" />`,
})
class Host {
  readonly summary = signal(true);
  readonly lists: EsgList[] = [
    { key: 'esg', title: 'ESG Check List', rows: [{ Question: 'Waste segregated?', Answer: 'Yes' }, { Question: 'Rain water harvesting?', Answer: 'Not Applicable' }] },
    { key: 'social', title: 'Social/OHS Check List', rows: [{ Question: 'First aid kit?', Answer: 'No' }, { Question: 'Fire exits marked?', Answer: 'Yes' }] },
  ];
}

describe('ESG check lists', () => {
  it('shows the filter chips with their counts (no count tiles, 2026-12-14), which filter both lists', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.ze-tiles, [data-tile]')).toBeNull();
    const chip = (k: string) => el.querySelector(`[data-filter="${k}"] span`)!.textContent!.trim();
    expect([chip('all'), chip('yes'), chip('no'), chip('na')]).toEqual(['4', '2', '1', '1']);
    el.querySelector<HTMLButtonElement>('[data-filter="yes"]')!.click();
    fixture.detectChanges();
    expect([...el.querySelectorAll('.ze-card')].map((c) => c.querySelectorAll('.ze-row').length)).toEqual([1, 1]);
    el.querySelector<HTMLButtonElement>('[data-filter="na"]')!.click();
    fixture.detectChanges();
    expect(el.querySelectorAll('.ze-row').length).toBe(1);
    expect(el.querySelector('.ze-card[data-list="social"] .ze-empty')).not.toBeNull();
  });

  it('lists every question without tiles or chips when the summary is off (the assessor, 2026-12-14)', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.summary.set(false);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.ze-tiles')).toBeNull();
    expect(el.querySelector('.ze-chips')).toBeNull();
    expect(el.querySelectorAll('.ze-row').length).toBe(4);
  });

  it('shows one plain line, no chips or "0 questions" cards, when the unit answered no check list (2026-12-17)', () => {
    const fixture = TestBed.createComponent(Host);
    (fixture.componentInstance as { lists: EsgList[] }).lists = [
      { key: 'esg', title: 'ESG Check List', rows: [] },
      { key: 'social', title: 'Social/OHS Check List', rows: [] },
    ];
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-esg-none]')).not.toBeNull();
    expect(el.querySelector('.ze-chips')).toBeNull();
    expect(el.querySelector('.ze-card')).toBeNull();
    expect(el.textContent).not.toContain('0 questions');
  });

  it('names an unanswered list "Not answered by the unit" without a count when the other has answers', () => {
    const fixture = TestBed.createComponent(Host);
    (fixture.componentInstance as { lists: EsgList[] }).lists = [
      { key: 'esg', title: 'ESG Check List', rows: [{ Question: 'Waste segregated?', Answer: 'Yes' }] },
      { key: 'social', title: 'Social/OHS Check List', rows: [] },
    ];
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const social = el.querySelector('.ze-card[data-list="social"]')!;
    expect(social.querySelector('.ze-count')).toBeNull();
    expect(social.querySelector('.ze-empty')!.textContent!.trim()).toBe('Not answered by the unit.');
  });
});
