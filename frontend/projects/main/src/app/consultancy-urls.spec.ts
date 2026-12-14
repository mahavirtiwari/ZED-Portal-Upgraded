import { ConsultancyUrlSerializer, consultancyAddress, consultancyScreenUrl } from './consultancy-urls';

// 2026-12-15 (the user): the Consultancy portal's addresses name consultants and consultant organisations.
describe('ConsultancyUrlSerializer', () => {
  const s = new ConsultancyUrlSerializer();

  it('shows the consultancy names in the address and opens the shared screens', () => {
    expect(s.serialize(s.parse('/staff/users/assessors'))).toBe('/staff/users/consultants');
    expect(s.serialize(s.parse('/staff/users/assessors/ZEDCC4631?tab=1'))).toBe('/staff/users/consultants/ZEDCC4631?tab=1');
    expect(s.serialize(s.parse('/staff/users/agencies/new'))).toBe('/staff/users/consultant-organisations/new');
    expect(s.serialize(s.parse('/staff/users/my-assessors'))).toBe('/staff/users/my-consultants');
    expect(s.parse('/staff/users/consultants/ZEDCC4631').root.children['primary'].segments.map((x) => x.path)).toEqual(['staff', 'users', 'assessors', 'ZEDCC4631']);
    expect(s.parse('/staff/users/consultant-organisations').root.children['primary'].segments.map((x) => x.path)).toEqual(['staff', 'users', 'agencies']);
  });

  it('leaves every other address alone (no partial word matches)', () => {
    for (const url of ['/staff/users/bronze-agencies', '/staff/users/assessorsX', '/staff/consultancy/milestones/ZEDM000022/Gold', '/staff/users/organisation-tree']) {
      expect(consultancyAddress(url)).toBe(url);
      expect(consultancyScreenUrl(url)).toBe(url);
    }
  });
});
