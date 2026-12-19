import { LINK_TOKEN_HEADER, linkTokenHeaders, takeLinkToken } from './link-token';

describe('takeLinkToken (2026-12-19, security audit L-10)', () => {
  let start: string;
  beforeEach(() => (start = location.pathname + location.search + location.hash));
  afterEach(() => {
    history.replaceState(null, '', start);
    sessionStorage.clear();
  });

  it('reads #t= of new links and takes it out of the address', () => {
    history.replaceState(null, '', '/feedback/answer?x=1#t=abc-123');
    expect(takeLinkToken()).toBe('abc-123');
    expect(location.pathname + location.search + location.hash).toBe('/feedback/answer?x=1');
  });

  it('still reads ?t= of links sent before, and a reload uses the kept token', () => {
    history.replaceState(null, '', '/mis/enter?t=old.token&y=2');
    expect(takeLinkToken()).toBe('old.token');
    expect(location.search).toBe('?y=2');
    expect(takeLinkToken()).toBe('old.token');
    history.replaceState(null, '', '/other/page');
    expect(takeLinkToken()).toBe('');
  });

  it('takes the router\'s values when given', () => {
    history.replaceState(null, '', '/report/link');
    expect(takeLinkToken(null, 't=from.fragment')).toBe('from.fragment');
    expect(takeLinkToken('from.query')).toBe('from.query');
    expect(linkTokenHeaders('x')).toEqual({ [LINK_TOKEN_HEADER]: 'x' });
  });
});
