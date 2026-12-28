import { t } from '../../content/page-text';

// AssessmentFee.SpecialCategory (migration 0041): shared by the fee page and the incentive schemes' additional share (2026-12-29).

/** A category's name as shown (the code stays; the wording can be changed by the Admin). */
export function categoryName(category: number): string {
  switch (category) {
    case 0: return t('staff.feeStructure.category.general', 'General');
    case 1: return t('staff.feeStructure.category.sc', 'SC-owned MSME');
    case 3: return t('staff.feeStructure.category.st', 'ST-owned MSME');
    case 2: return t('staff.feeStructure.category.woman', 'Woman-owned MSME');
    case 4: return t('staff.feeStructure.category.aspirational', 'Aspirational district');
    case 5: return t('staff.feeStructure.category.lwe', 'LWE district');
    case 6: return t('staff.feeStructure.category.himalayan', 'Himalayan region');
    case 7: return t('staff.feeStructure.category.island', 'Island territory');
    case 8: return t('staff.feeStructure.category.ner', 'North Eastern Region');
    default: return t('staff.feeStructure.category.other', 'Special category {number}', { number: category });
  }
}

/** The order the categories are listed in: General, the owners' categories, then the regions. */
export const CATEGORY_ORDER = [0, 1, 3, 2, 4, 5, 6, 7, 8];
export const categoryRank = (category: number) => { const i = CATEGORY_ORDER.indexOf(category); return i < 0 ? 99 : i; };
