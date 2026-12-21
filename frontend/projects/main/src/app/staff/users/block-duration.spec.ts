import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ConfirmAsk, ConfirmDialog, ConfirmResult } from '../confirm-dialog';
import {
  BlockChoice, BlockDuration, blockChoiceError, blockEnd, blockPeriodText, blockRequest, blockUntilOf, blockedLabel, blockedOnLabel,
} from './block-duration';

/** 2026-12-10 (the user: "Please provide option for duration selection during the block of users ... with lifetime block also"). */
describe('Block duration', () => {
  const today = new Date(2026, 11, 10);

  it('works out the end day of each period, and none for lifetime', () => {
    expect(blockEnd({ period: '7d' }, today)).toEqual(new Date(2026, 11, 17));
    expect(blockEnd({ period: '15d' }, today)).toEqual(new Date(2026, 11, 25));
    expect(blockEnd({ period: '1m' }, today)).toEqual(new Date(2027, 0, 10));
    expect(blockEnd({ period: '3m' }, today)).toEqual(new Date(2027, 2, 10));
    expect(blockEnd({ period: '6m' }, today)).toEqual(new Date(2027, 5, 10));
    expect(blockEnd({ period: '1y' }, today)).toEqual(new Date(2027, 11, 10));
    expect(blockEnd({ period: 'date', date: '2027-01-31' }, today)).toEqual(new Date(2027, 0, 31));
    expect(blockEnd({ period: 'lifetime' }, today)).toBeNull();
    expect(blockUntilOf({ period: '7d', until: null }, today)).toBe('2026-12-17');
    expect(blockUntilOf({ period: 'lifetime', until: null }, today)).toBeNull();
  });

  it('asks for a choice and a date after today, within 10 years', () => {
    expect(blockChoiceError(null, today)).toBe('Please choose how long the login is blocked.');
    expect(blockChoiceError({ period: 'date', date: null }, today)).toBe('Please choose the date until which the login is blocked.');
    expect(blockChoiceError({ period: 'date', date: '2026-12-10' }, today)).toBe('Please choose a date after today.');
    expect(blockChoiceError({ period: 'date', date: '2037-01-01' }, today)).toBe('Please choose a date within 10 years.');
    expect(blockChoiceError({ period: 'date', date: '2026-12-11' }, today)).toBe('');
    expect(blockChoiceError({ period: 'lifetime' }, today)).toBe('');
    expect(blockRequest({ period: 'date', date: '2027-01-31' })).toEqual({ period: 'date', until: '2027-01-31' });
    expect(blockRequest({ period: '3m', date: '2027-01-31' })).toEqual({ period: '3m', until: null });
  });

  it('labels a blocked login and a history entry with its period', () => {
    expect(blockedLabel('2027-03-10T00:00:00')).toBe('Blocked until 10 Mar 2027');
    expect(blockedLabel(null)).toBe('Blocked permanently');
    // 2026-12-22: with the day it was blocked.
    expect(blockedOnLabel('2026-12-19T09:00:00', '2026-12-28T00:00:00')).toBe('Blocked on 19 Dec 2026 · until 28 Dec 2026');
    expect(blockedOnLabel('2026-12-19T09:00:00', null)).toBe('Blocked on 19 Dec 2026 · permanently');
    expect(blockedOnLabel(null, '2026-12-28T00:00:00')).toBe('Blocked until 28 Dec 2026');
    expect(blockPeriodText('3m', '2027-03-10T00:00:00')).toBe('for 3 months, until 10 Mar 2027');
    expect(blockPeriodText('date', '2027-03-10T00:00:00')).toBe('until 10 Mar 2027');
    expect(blockPeriodText('lifetime', null)).toBe('permanently');
    expect(blockPeriodText(null, null)).toBe('');
  });

  it('shows the eight choices and what the chosen one means', () => {
    @Component({ imports: [BlockDuration], template: `<zed-block-duration [(choice)]="choice" />` })
    class Host { readonly choice = signal<BlockChoice | null>(null); }
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const options = [...el.querySelectorAll<HTMLLabelElement>('.bd-opt')];
    expect(options.map((o) => o.textContent!.trim())).toEqual(
      ['7 days', '15 days', '1 month', '3 months', '6 months', '1 year', 'Until a date', 'Lifetime (permanent)']);
    expect(el.querySelector('.bd-sum')!.textContent).toContain('Choose a period');

    options[7].querySelector('input')!.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.choice()).toEqual({ period: 'lifetime', date: null });
    expect(el.querySelector('.bd-sum')!.textContent).toContain('Blocked permanently');
    expect(el.querySelector('.bd-sum')!.textContent).toContain('Only an unblock by an authorised user brings the login back.');

    options[0].querySelector('input')!.click();
    fixture.detectChanges();
    expect(el.querySelector('.bd-sum')!.textContent).toContain('Blocked until');
    expect(el.querySelector('.bd-sum')!.textContent).toContain('unblocked automatically');

    options[6].querySelector('input')!.click();
    fixture.detectChanges();
    expect(el.querySelector('input[type="date"]')).not.toBeNull();
  });

  it('is asked by the block pop-up, which sends the choice with the reason', async () => {
    @Component({ imports: [ConfirmDialog], template: `<zed-confirm-dialog [ask]="ask" (decided)="got = $event" />` })
    class Host {
      ask: ConfirmAsk = { title: 'Block A?', confirmLabel: 'Block', danger: true, duration: true, reason: { label: 'Reason' } };
      got: ConfirmResult | null = null;
    }
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    const confirm = () => [...el.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent!.trim() === 'Block')!;
    const reason = el.querySelector<HTMLTextAreaElement>('textarea')!;
    reason.value = 'Absent';
    reason.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    await fixture.whenStable();
    confirm().click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(fixture.componentInstance.got).toBeNull();
    expect(el.textContent).toContain('Please choose how long the login is blocked.');

    el.querySelectorAll<HTMLInputElement>('.bd-opt input')[3].click();
    fixture.detectChanges();
    await fixture.whenStable();
    confirm().click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(fixture.componentInstance.got?.reason).toBe('Absent');
    expect(fixture.componentInstance.got?.block).toEqual({ period: '3m', until: null });
  });
});
