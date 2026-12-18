import { requirementCode } from '../src/checkpoints';

describe('requirementCode', () => {
  it("numbers a requirement by its own code, as the web and the reports (2026-12-18)", () => {
    // Requirement 2 disabled: the third one keeps its code 3 instead of becoming 2.
    expect(requirementCode('5', 1, '3')).toBe('5.3');
  });

  it('falls back to the position when the portal sent no code', () => {
    expect(requirementCode('5', 1, null)).toBe('5.2');
    expect(requirementCode('5', 1, '  ')).toBe('5.2');
    expect(requirementCode(null, 0)).toBe('1');
  });
});
