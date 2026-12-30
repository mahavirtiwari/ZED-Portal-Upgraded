import { pictureClock, dateText } from './date-text';

describe('dateText', () => {
  it('writes every stored date the same way', () => {
    expect(dateText('December 8, 2026')).toBe('08 Dec 2026');
    expect(dateText('December 18, 2026 06:24 AM')).toBe('18 Dec 2026, 06:24 AM');
    expect(dateText('Dec 2, 2026 5:57 PM')).toBe('02 Dec 2026, 05:57 PM');
    expect(dateText('2026-12-18T14:05:00')).toBe('18 Dec 2026, 02:05 PM');
    expect(dateText('May 7, 2026')).toBe('07 May 2026');
  });

  it('writes a visit of several days as one range', () => {
    expect(dateText('November 16 – 17, 2026')).toBe('16 – 17 Nov 2026');
    expect(dateText('November 30 – December 2, 2026')).toBe('30 Nov – 02 Dec 2026');
    expect(dateText('December 30, 2026 – January 2, 2027')).toBe('30 Dec 2026 – 02 Jan 2027');
  });

  it('changes only the date inside a sentence and leaves other texts alone', () => {
    expect(dateText('The reply was not submitted by December 17, 2026.')).toBe('The reply was not submitted by 17 Dec 2026.');
    expect(dateText('Plot 12, March 2026, Phase 3')).toBe('Plot 12, March 2026, Phase 3');
    expect(dateText('18 Dec 2026')).toBe('18 Dec 2026');
    expect(dateText('Not yet')).toBe('Not yet');
    expect(dateText(null)).toBe('');
  });
});

describe('pictureClock (2026-12-30): a picture against the time it was received', () => {
  it('finds a picture dated later than it was received, and one received later without a fault', () => {
    expect(pictureClock('Dec 30, 2026 7:00 PM', 'December 30, 2026 04:00 PM')).toEqual({ received: '30 Dec 2026, 04:00 PM', ahead: true, apart: true });
    expect(pictureClock('Dec 30, 2026 10:00 AM', 'December 30, 2026 04:00 PM')).toMatchObject({ ahead: false, apart: true });
    expect(pictureClock('Dec 30, 2026 4:05 PM', 'December 30, 2026 04:00 PM')).toMatchObject({ ahead: false, apart: false });
    expect(pictureClock('Dec 30, 2026', 'December 30, 2026 04:00 PM')).toBeNull();
    expect(pictureClock(null, 'December 30, 2026 04:00 PM')).toBeNull();
  });
});
