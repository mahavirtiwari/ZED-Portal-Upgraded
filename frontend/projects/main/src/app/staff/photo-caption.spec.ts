import { TestBed } from '@angular/core/testing';
import { PhotoMeta, PhotoName, photoCoordinates, photoTime } from './photo-caption';

describe('photo caption (2026-12-03)', () => {
  it('reads the stored times as "02 Dec 2026, 05:57 PM"', () => {
    expect(photoTime('December 02, 2026 05:57 PM')).toBe('02 Dec 2026, 05:57 PM');
    expect(photoTime('December 02, 2026 17:57 PM')).toBe('02 Dec 2026, 05:57 PM');
    expect(photoTime('Nov 7, 2026 9:05 AM')).toBe('07 Nov 2026, 09:05 AM');
    expect(photoTime('2026-12-02T00:10:00')).toBe('02 Dec 2026, 12:10 AM');
    expect(photoTime('02 Dec 2026')).toBe('02 Dec 2026');
    expect(photoTime('')).toBe('');
    expect(photoTime(null)).toBe('');
  });

  it('gives the coordinates with 5 decimals, none without a fix', () => {
    expect(photoCoordinates('28.5685772', '77.2198576')).toBe('28.56858, 77.21986');
    expect(photoCoordinates('0', '0')).toBeNull();
    expect(photoCoordinates('', '77.2')).toBeNull();
    expect(photoCoordinates(null, null)).toBeNull();
    expect(photoCoordinates('abc', '77.2')).toBeNull();
  });

  it('shows a name of up to 100 characters whole, a longer one cut with "more" (no "…")', () => {
    const fixture = TestBed.createComponent(PhotoName);
    fixture.componentRef.setInput('name', 'Boiler room');
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent!.trim()).toBe('Boiler room');
    expect(el.querySelector('.pn-more')).toBeNull();

    const long = 'a'.repeat(99) + ' ' + 'b'.repeat(150);
    fixture.componentRef.setInput('name', long);
    fixture.detectChanges();
    expect(el.querySelector('.pn')!.textContent).toBe('a'.repeat(99));
    expect(el.querySelector('.pn')!.getAttribute('title')).toBe(long);
    (el.querySelector('.pn-more') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('.pn')!.textContent).toBe(long);
    expect(el.querySelector('.pn-more')!.textContent!.trim()).toBe('less');
  });

  it('puts the time and the location on one line; the coordinates do not break; "No location" only when asked', () => {
    const fixture = TestBed.createComponent(PhotoMeta);
    fixture.componentRef.setInput('taken', 'December 02, 2026 05:57 PM');
    fixture.componentRef.setInput('lat', '28.5685772');
    fixture.componentRef.setInput('lng', '77.2198576');
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const line = el.querySelector('[data-photo-meta]')!;
    expect(line.textContent!.replace(/\s+/g, ' ').trim()).toBe('Captured on 02 Dec 2026, 05:57 PM · Location 28.56858, 77.21986');
    expect(getComputedStyle(el.querySelector('.pm-loc')!).whiteSpace).toBe('nowrap');
    expect(parseFloat(getComputedStyle(line).fontSize)).toBeGreaterThanOrEqual(11);

    fixture.componentRef.setInput('lat', null);
    fixture.detectChanges();
    expect(el.textContent!.replace(/\s+/g, ' ').trim()).toBe('Captured on 02 Dec 2026, 05:57 PM');
    fixture.componentRef.setInput('showNone', true);
    fixture.detectChanges();
    expect(el.textContent!.replace(/\s+/g, ' ').trim()).toBe('Captured on 02 Dec 2026, 05:57 PM · No location');
  });

  // 2026-12-30 (the user: a closing picture showing 7 PM that was received at 4 PM).
  it('shows when a picture was received when that is not its own time, in red when it shows a later time', () => {
    const fixture = TestBed.createComponent(PhotoMeta);
    const el = fixture.nativeElement as HTMLElement;
    const line = (taken: string, received: string | null, always = false) => {
      fixture.componentRef.setInput('taken', taken);
      fixture.componentRef.setInput('received', received);
      fixture.componentRef.setInput('always', always);
      fixture.detectChanges();
      return el.textContent!.replace(/\s+/g, ' ').trim();
    };
    expect(line('Dec 30, 2026 7:00 PM', 'December 30, 2026 16:00 PM')).toBe('Captured on 30 Dec 2026, 07:00 PM · Time does not match: received on 30 Dec 2026, 04:00 PM');
    expect(el.querySelector('.pm-ahead')).not.toBeNull();
    expect(line('Dec 30, 2026 11:00 AM', 'December 30, 2026 16:00 PM')).toBe('Captured on 30 Dec 2026, 11:00 AM · Received on 30 Dec 2026, 04:00 PM');
    expect(el.querySelector('.pm-ahead')).toBeNull();
    expect(line('Dec 30, 2026 3:55 PM', 'December 30, 2026 16:00 PM')).toBe('Captured on 30 Dec 2026, 03:55 PM');
    expect(line('Dec 30, 2026 3:55 PM', 'December 30, 2026 16:00 PM', true)).toBe('Captured on 30 Dec 2026, 03:55 PM · Received on 30 Dec 2026, 04:00 PM');
    expect(line('Dec 30, 2026 3:55 PM', null, true)).toBe('Captured on 30 Dec 2026, 03:55 PM');
  });
});
