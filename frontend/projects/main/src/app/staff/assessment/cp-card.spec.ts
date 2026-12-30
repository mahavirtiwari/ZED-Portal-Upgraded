import { Checkpoint } from './checkpoint-dialog';
import { checkpointFiles, photoEvidence, showsDesktop } from './cp-card';

const cp = (id: number, evidences: { id: number; name: string; mandatory?: boolean }[]): Checkpoint => ({
  id, requirementId: 11, optionCode: String(id), text: 'Checkpoint ' + id, actions: [],
  evidences: evidences.map((e) => ({ id: e.id, name: e.name, mandatory: !!e.mandatory, uploaded: true, verified: null })),
  desktop: null, site: null, baseline: null, review1: null, review2: null,
});

describe('checkpoint card evidences (2026-12-11)', () => {
  const files = [
    { name: 'Policy', url: '/f/1.pdf', date: 'Dec 2', id: '31' },
    { name: 'Training record', url: '/f/2.pdf', date: '', id: '32' },
    { name: 'Other paper', url: '/f/3.pdf', date: '', id: '33' },
  ];

  it('gives each checkpoint its own documents by id or name, only the ones sent (2026-12-14), and the rest to a checkpoint without a list', () => {
    const all = [cp(1, [{ id: 31, name: 'Quality policy', mandatory: true }]), cp(2, [{ id: 99, name: 'training record' }, { id: 98, name: 'Attendance' }]), cp(3, [])];
    const one = checkpointFiles(all[0], all, files);
    expect(one.map((e) => [e.name, e.url, !!e.mandatory, !!e.missing])).toEqual([['Policy', '/f/1.pdf', true, false]]);
    expect(one[0].detail).toBe('Uploaded Dec 2');
    const two = checkpointFiles(all[1], all, files);
    expect(two.map((e) => [e.name, e.url, !!e.missing])).toEqual([['Training record', '/f/2.pdf', false]]);
    // A row without a file (e.g. not asked from the unit) is not shown.
    expect(checkpointFiles(all[0], all, [{ name: 'Quality policy', url: null, date: '', id: '31' }])).toEqual([]);
    expect(checkpointFiles(all[2], all, files).map((e) => e.name)).toEqual(['Other paper']);
  });

  it('puts the documents of no checkpoint under the first one when every checkpoint has a list', () => {
    const all = [cp(1, [{ id: 31, name: 'Policy' }]), cp(2, [{ id: 32, name: 'Training record' }])];
    expect(checkpointFiles(all[0], all, files).map((e) => e.name)).toEqual(['Policy', 'Other paper']);
    expect(checkpointFiles(all[1], all, files).map((e) => e.name)).toEqual(['Training record']);
  });

  it('shows a site photo with where and how far from the unit it was taken', () => {
    const near = photoEvidence({ name: 'Board', url: '/p/1.jpg', latitude: '21.2131', longitude: '72.8506', createdDate: null }, { lat: 21.2131, lng: 72.8506 });
    expect(near.photo).toBe(true);
    expect(near.far).toBe(false);
    expect(near.detail).toContain('from the unit');
    const far = photoEvidence({ name: '', url: '/p/2.jpg', latitude: '28.56858', longitude: '77.21986' }, { lat: 21.2131, lng: 72.8506 });
    expect(far.far).toBe(true);
    expect(far.name).toBe('Photo taken on site');
    expect(photoEvidence({ name: 'X', url: null }, null).detail).toBe('Location not recorded');
  });

  it('lists a mandatory document to check at its source though the unit did not send it (2026-12-30, rule 51)', () => {
    const all = [cp(1, [{ id: 31, name: 'Fire NOC', mandatory: true }])];
    const source = { state: 'open' as const, holds: true, at: '', remarks: '', files: [] };
    const file = { name: 'Fire NOC', url: null, date: '', id: '31', source };
    expect(checkpointFiles(all[0], all, [file]).map((e) => [e.name, e.detail, e.url])).toEqual([['Fire NOC', 'Not uploaded by the unit', null]]);
    expect(checkpointFiles(all[0], all, [{ ...file, source: { ...source, holds: false } }])).toEqual([]);
  });

  it('gives a photo its place and time apart, for the row icons (2026-12-19)', () => {
    const p = photoEvidence({ name: 'Board', url: '/p/1.jpg', latitude: '21.2131', longitude: '72.8506', createdDate: null }, { lat: 21.2131, lng: 72.8506 });
    expect(p.place).toContain('from the unit');
    expect(p.detail.startsWith(p.place!)).toBe(true);
  });

  it('shows the desktop part by the case flow, or where the checkpoint has a desktop answer (2026-12-19)', () => {
    const plain = cp(1, []);
    expect(showsDesktop('DesktopOnsite', plain)).toBe(true);
    expect(showsDesktop('Desktop', plain)).toBe(true);
    expect(showsDesktop('', plain)).toBe(true);
    expect(showsDesktop(undefined, plain)).toBe(true);
    expect(showsDesktop('Onsite', plain)).toBe(false);
    expect(showsDesktop('Remote', plain)).toBe(false);
    expect(showsDesktop('Remote', { ...plain, desktop: { value: 'Yes', actions: [], remarks: null } })).toBe(true);
  });
});
