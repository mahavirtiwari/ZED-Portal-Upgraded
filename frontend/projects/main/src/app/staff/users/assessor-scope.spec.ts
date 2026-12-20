import { coversUnit, mayAssess, scopeChips } from './assessor-scope';
import { siteAssessorsFor } from '../site-assessment/sa-allot-actions';
import { assessorsForUnit } from '../assessment/da-allot-actions';
import { typeOfTicks } from './assessor-form';
import { levelFlowsFor } from '../settings/certification-levels';

describe('assessor levels and modes (2026-11-14)', () => {
  it('offers an assessor only for the levels and modes it is ticked for', () => {
    const a = { assessments: [{ level: 'Bronze', modes: ['Desktop'] }, { level: 'Silver', modes: ['Desktop', 'Onsite'] }] };
    expect(mayAssess(a, 'bronze', 'Desktop')).toBe(true);
    expect(mayAssess(a, 'Bronze', 'Onsite')).toBe(false);
    expect(mayAssess(a, 'Gold', 'Desktop')).toBe(false);
    // No ticks in the answer (surveillance): not limited.
    expect(mayAssess({}, 'Gold', 'Onsite')).toBe(true);
    expect(scopeChips([{ level: 'ZEDX', modes: ['Desktop', 'Onsite'] }])).toEqual(['ZED-X: Desktop, Onsite']);
  });

  it('keeps the old type in step with the ticks', () => {
    expect(typeOfTicks({ Bronze: ['Desktop'] })).toBe('BronzeAssessor');
    expect(typeOfTicks({ Bronze: ['Desktop'], Gold: ['Onsite'] })).toBe('Assessor');
    expect(typeOfTicks({ Bronze: [] })).toBe('');
  });

  it('lets every level choose every flow the server runs (2026-11-15)', () => {
    expect(levelFlowsFor('Bronze', ['Desktop', 'DesktopOnsite'])).toEqual(['Desktop', 'DesktopOnsite']);
    expect(levelFlowsFor('Gold', ['Desktop', 'DesktopOnsite'])).toEqual(['Desktop', 'DesktopOnsite']);
    expect(levelFlowsFor('PLATINUM', ['Desktop', 'DesktopOnsite'])).toEqual(['Desktop', 'DesktopOnsite']);
  });

  // 2026-11-30 (the owner): assessors by the states and NIC sectors the agency set on them, as the agencies.
  it('offers an assessor only for the units in its states and NIC sectors', () => {
    const unit = { Certification: 'Bronze', PlantState: 'CHHATTISGARH', NicSector: '24', AssessmentMode: 'Onsite' };
    const ticks = [{ level: 'Bronze', modes: ['Desktop', 'Onsite'] }];
    const karnataka = { userId: 'A1', userName: 'One', assessments: ticks, states: ['KARNATAKA'], nicSectors: [] };
    const everywhere = { userId: 'A2', userName: 'Two', assessments: ticks, states: [], nicSectors: ['24'] };
    const otherSector = { userId: 'A3', userName: 'Three', assessments: ticks, states: ['Chhattisgarh'], nicSectors: ['10'] };
    expect(coversUnit(karnataka, unit)).toBe(false);
    expect(coversUnit(everywhere, unit)).toBe(true);
    expect(coversUnit(otherSector, unit)).toBe(false);
    expect(coversUnit(karnataka, { Certification: 'Bronze' })).toBe(true);   // the unit's not known: no limit
    expect(siteAssessorsFor(unit, [karnataka, everywhere, otherSector], false).map((a) => a.userId)).toEqual(['A2']);
    expect(assessorsForUnit(unit, [], [karnataka, everywhere, otherSector]).map((a) => a.userId)).toEqual(['A2']);
  });

  // 2026-12-20 (migration 0259): the agency, or the Master Admin above it, no longer covers the unit: no assessor is offered.
  it('offers no assessor for a unit the owner chain leaves out', () => {
    const unit = { Certification: 'Bronze', AssessmentMode: 'Onsite', OwnerBlocked: true };
    const ticks = [{ level: 'Bronze', modes: ['Desktop', 'Onsite'] }];
    const anyone = { userId: 'A1', userName: 'One', assessments: ticks, states: [], nicSectors: [] };
    expect(siteAssessorsFor(unit, [anyone], false)).toEqual([]);
    expect(assessorsForUnit(unit, [], [anyone])).toEqual([]);
    expect(assessorsForUnit({ ...unit, OwnerBlocked: false }, [], [anyone]).map((a) => a.userId)).toEqual(['A1']);
  });
});
