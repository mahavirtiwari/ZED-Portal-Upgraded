import { inrNumber } from './inr-number';

describe('inrNumber', () => {
  it('groups digits the Indian way with two decimals', () => {
    expect(inrNumber(265500)).toBe('2,65,500.00');
    expect(inrNumber(53100, '1.0-2')).toBe('53,100');
    expect(inrNumber('1234567.5')).toBe('12,34,567.50');
  });

  it('shows nothing for no amount', () => {
    expect(inrNumber(null)).toBe('');
    expect(inrNumber('abc')).toBe('');
  });
});
