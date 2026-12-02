import { GateItem, liveGate } from './submit-gate';

const item = (key: string, ...labels: string[]): GateItem => ({ key, lead: key + ':', links: labels.map((label) => ({ label, go: () => undefined })) });

// 2026-12-02: the block above Final Submit follows the page after a refusal instead of keeping the refusal as it was.
describe('liveGate', () => {
  const refused = { message: 'Assessor remarks are needed for requirement 7.1.', items: [item('params', 'Leadership'), item('remarks', '7.1')] };

  it('shows nothing before a refusal', () => {
    expect(liveGate(null, [item('params', 'Leadership')])).toBeNull();
  });

  it("keeps the server's message while the list is as it was", () => {
    expect(liveGate(refused, refused.items)).toEqual({ message: refused.message, items: refused.items });
  });

  it('shows the list as it is now, with the general title, once it changed', () => {
    const now = [item('params', 'Leadership')];
    expect(liveGate(refused, now)).toEqual({ message: null, items: now });
  });

  it('goes once every listed item is done', () => {
    expect(liveGate(refused, [])).toBeNull();
  });

  it('keeps a refusal the page listed nothing for until the next final submit', () => {
    expect(liveGate({ message: 'Server only reason.', items: [] }, [])).toEqual({ message: 'Server only reason.', items: [] });
  });
});
