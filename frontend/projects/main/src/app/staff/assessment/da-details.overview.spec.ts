import { basicAttention, basicMissing, basicRaised } from './da-details.overview';

describe('basic information counts (2026-11-21)', () => {
  const details = (photos: Record<string, unknown>[], products: Record<string, unknown>[] = []) =>
    ({ photos, products, ncRounds: [] }) as unknown as Parameters<typeof basicRaised>[0];

  it('counts a missing site exterior photo as needing attention, not a missing selfie (2026-12-02: the selfie left the tab)', () => {
    expect(basicMissing(details([{ PhotoType: 'SiteExteriorPhotos', IsVerified: 'Yes' }]))).toEqual({ siteExterior: false, count: 0 });
    const d = details([{ PhotoType: 'Selfie' }]);
    expect(basicRaised(d)).toBe(0);
    expect(basicMissing(d)).toEqual({ siteExterior: true, count: 1 });
    expect(basicAttention(d)).toBe(1);
  });

  it('adds the items raised as NC to the missing ones', () => {
    const d = details([{ PhotoType: 'Selfie' }, { PhotoType: 'SiteExteriorPhotos', IsVerified: 'No' }], [{ IsVerified: 'No' }]);
    expect(basicMissing(d).count).toBe(0);
    expect(basicAttention(d)).toBe(2);
    expect(basicAttention(details([]))).toBe(1);
    expect(basicAttention(null)).toBe(0);
  });
});
