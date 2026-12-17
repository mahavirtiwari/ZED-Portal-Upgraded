import { setPageTexts } from '../content/page-text';
import { AttentionItem, attentionLabel } from './attention';

/** 2026-12-17 (the user): the "Needs your attention" tiles' words come from Admin → Texts (staff.attention.item.*). */
describe('attentionLabel', () => {
  const item = (key: string, extra: Partial<AttentionItem> = {}): AttentionItem =>
    ({ key, label: 'Server words', count: 1, link: '/staff/monitoring', query: null, tone: 'bad', icon: 'clock', ...extra });

  afterEach(() => setPageTexts(null));

  it('shows the page\'s own words for a known tile, and the server\'s for one it does not know', () => {
    expect(attentionLabel(item('allot'))).toBe('Units awaiting allotment');
    expect(attentionLabel(item('sa-allot'))).toBe('Site assessments awaiting an assessor');
    expect(attentionLabel(item('something-new'))).toBe('Server words');
  });

  it('shows the Admin\'s words', () => {
    setPageTexts([
      { key: 'staff.attention.item.ncOverdue', enabled: true, html: 'NC closure dates passed' },
      { key: 'staff.attention.item.partialReview', enabled: true, html: 'Partially rejected cases' },
      { key: 'staff.attention.item.partialReviewBy', enabled: true, html: '{label}: review by {date}' },
    ]);
    expect(attentionLabel(item('nc-overdue'))).toBe('NC closure dates passed');
    expect(attentionLabel(item('partial-review', { reviewBy: '2027-01-01', reviewPassed: false }))).toBe('Partially rejected cases: review by 01 Jan 2027');
  });

  it('words the partial rejections\' first review date, a window already over, or neither', () => {
    expect(attentionLabel(item('partial-review', { reviewBy: '2027-01-01', reviewPassed: false }))).toBe('Partial rejections to review (first by 01 Jan 2027)');
    expect(attentionLabel(item('partial-review', { reviewBy: null, reviewPassed: true }))).toBe('Partial rejections to review (review date passed)');
    expect(attentionLabel(item('partial-review', { count: 0 }))).toBe('Partial rejections to review');
  });
});
