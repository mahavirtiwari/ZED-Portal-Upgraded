import type { CaseStudyGroupView, CaseStudyOwner, CaseStudyPhoto, CaseStudySavings } from '../case-study/case-study.api';

/**
 * What the handholding milestone report's pages show (2026-12-23, approved design docs/designs/milestone-reports.html;
 * Documents/ReportPageMilestone.cs on the server). Dates are yyyy-MM-dd; an answer is Yes, Partial, No or '' (not recorded),
 * one for each milestone up to the report's.
 */
export interface MilestoneUnit {
  address: string; latitude: string; longitude: string; udyam: string; enterpriseType: string;
  nic: { digits: string; name: string; code: string; description: string }[];
  products: string[]; rawMaterials: string[]; exterior: CaseStudyPhoto | null; contactName: string; contactDesignation: string;
  existingBadge: string | null; badge: string | null;
}
export interface MilestonePerson { role: 'lead' | 'co' | 'expert'; name: string; days: string[] }
/** open, zed (Training on ZED), plan (training on the handholding plan), close. */
export interface MilestoneEvent {
  kind: 'open' | 'zed' | 'plan' | 'close'; date: string; time: string; topic: string; text: string; by: string; people: { label: string; value: string }[];
}
export interface MilestoneAction { text: string; done: boolean | null }
export interface MilestoneCheckpoint {
  number: string; text: string; points: string[]; results: string[]; gaps: string[]; remarks: string[]; actions: MilestoneAction[];
}
/** gaps and actions: those that belong to the requirement, not to one checkpoint. */
export interface MilestoneRequirement {
  number: string; text: string; results: string[]; checkpoints: MilestoneCheckpoint[]; gaps: string[]; actions: MilestoneAction[];
  days: string; technology: string[]; rationale: string; remarks: string[];
}
export interface MilestoneParameter { number: string; name: string; exempted: boolean; results: string[]; requirements: MilestoneRequirement[] }
export interface MilestoneSign { name: string; date: string }
export interface MilestoneDetail {
  unit: MilestoneUnit; organisation: string; visitDays: string[]; team: MilestonePerson[]; events: MilestoneEvent[]; parameters: MilestoneParameter[];
  figures: CaseStudyGroupView[]; owner: CaseStudyOwner | null; closingRemarks: string;
  /** 2026-12-23: Milestone 3's savings (App Forms fields shown "As a saving"). */
  savings?: CaseStudySavings | null;
  submitted: MilestoneSign; checked: MilestoneSign; accepted: MilestoneSign;
}
