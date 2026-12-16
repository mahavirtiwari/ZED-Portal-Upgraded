import { clausesOf, itemHeading } from './scheme-text';
import { FormSection } from './incentive-schemes.api';

describe('scheme texts', () => {
  it('reads numbered clauses with lettered sub-clauses and continued lines', () => {
    const c = clausesOf('Intro line\n1. One\ncontinued\n2) Two:\n   a. A\n   (b) B\n10. Ten')!;
    expect(c.intro).toEqual(['Intro line']);
    expect(c.clauses.map((x) => x.num)).toEqual(['1', '2', '10']);
    expect(c.clauses[0].text).toBe('One continued');
    expect(c.clauses[1].subs).toEqual([{ letter: 'a', text: 'A' }, { letter: 'b', text: 'B' }]);
  });

  it('leaves a text without numbered lines as written', () => {
    expect(clausesOf('Keep the invoice ready.')).toBeNull();
    expect(clausesOf(null)).toBeNull();
  });

  it('names an item by its copied name, else its first text, with two more answers', () => {
    const s: FormSection = { key: 'e', title: 'E', repeating: true, minItems: 1, maxItems: 3, fields: [
      { key: 'name', label: 'Name', type: 'copy', required: false, copyOf: 'c.name' },
      { key: 'no', label: 'No', type: 'text', required: true },
      { key: 'on', label: 'On', type: 'date', required: true },
      { key: 'mode', label: 'Mode', type: 'choice', required: true },
    ] };
    expect(itemHeading(s, { saved: true, values: { name: 'ISO 9001', no: 'INV-1', on: '2026-12-11', mode: 'Online' } }))
      .toEqual({ title: 'ISO 9001', line: ['INV-1', '11-12-2026'] });
    expect(itemHeading(s, { saved: true, values: { no: 'INV-1', mode: 'Online' } })).toEqual({ title: 'INV-1', line: ['Online'] });
  });
});
