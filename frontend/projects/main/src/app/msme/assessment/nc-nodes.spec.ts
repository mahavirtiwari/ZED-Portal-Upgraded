import { dedupeRemarks, dueOf, helpCheckpointOf } from './nc-nodes';

describe('NC nodes (the ZED MSME app\'s rules on the web)', () => {
  it('keeps each remark line once', () => {
    expect(dedupeRemarks('Org chart missing\n  org chart   MISSING \n\nNot signed\r\nNot signed')).toBe('Org chart missing\nNot signed');
    expect(dedupeRemarks(null)).toBe('');
  });

  it('finds a checkpoint\'s help by its code ("02" = "2"), else by its text', () => {
    const help = {
      sectionCode: '1', requirementCode: '1', requirementName: null, purpose: null, video: null,
      checkpoints: [
        { optionCode: '2', text: 'Chart approved', answer: 'No' as const, remarks: null, whatToDo: [], templates: [] },
        { optionCode: '9', text: 'Owners  named', answer: 'Partial' as const, remarks: null, whatToDo: [], templates: [] },
      ],
    };
    expect(helpCheckpointOf(help, { OptionCode: '02', OptionName: 'x' })?.text).toBe('Chart approved');
    expect(helpCheckpointOf(help, { OptionCode: '3', OptionName: 'owners named' })?.optionCode).toBe('9');
    expect(helpCheckpointOf(help, { OptionCode: '4', OptionName: 'other' })).toBeNull();
  });

  it('counts the days left to the last day', () => {
    const today = new Date(2026, 11, 22);
    expect(dueOf('2027-01-05', today)?.days).toBe(14);
    expect(dueOf('2026-12-22', today)?.days).toBe(0);
    expect(dueOf('2026-12-20', today)?.days).toBe(-2);
    expect(dueOf('', today)).toBeNull();
  });
});
