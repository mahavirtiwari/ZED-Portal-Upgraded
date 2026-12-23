import { t } from '../../../content/page-text';

/**
 * 2026-12-18: the handholding milestone's Basic Information sections and which way each figure should move, shared by the staff
 * milestone page and the unit's own milestone page (zed-milestone-basic-info). Moved from milestone-details.ts.
 */

export interface BasicInfoField {
  field: string;
  readonly label: string;
  /** Half width (the energy sources' unit and share). */
  half?: boolean;
  /** Black sub-heading above the field (the energy source). */
  readonly heading?: string;
  /** 2026-12-23: a field of the Admin's own (App Forms), with its answers. */
  own?: BasicFormField;
}

/** 2026-12-23: the consultant's form as the case was paid with it (HandholdingBasicForm on the server). */
export interface BasicFormField { key: string; label: string; type: string; milestone: number | null; caseStudy: string | null; better: string | null; figure: string | null; at1: string; at3: string }
export interface BasicFormSection { key: string; custom: boolean; on: boolean; milestone: number | null; renamed: string | null; fields: BasicFormField[] }

/**
 * 2026-12-14 (Basic Information redesign): which way a figure should move between milestones; a change the better way is
 * green, the other way red. Figures not listed (deliveries, energy units and shares, text answers) show no colour.
 */
export const BASIC_INFO_BETTER: Record<string, 'lower' | 'higher'> = {
  NumOfAccedents: 'lower', NumOfNearMisses: 'lower', ManHoursLast: 'lower', LosttimeInjuryfreqRate: 'lower',
  NumOfDeliveriesOntimeFull: 'higher', MeanTimeToRepair: 'lower', MeanTimeBetweenFailure: 'higher', TotalCost: 'lower',
  Cox: 'lower', Nox: 'lower', Sox: 'lower', SuspPertiMaterial: 'lower', TotSuspenSolid: 'lower', BioChemOxyDemand: 'lower',
  SolidWaste: 'lower', PlasticWaste: 'lower', Ewaste: 'lower', hazardWaste: 'lower', NoiseLevel: 'lower',
  EmpEngagedInActivities: 'higher', NumOfSuggestions: 'higher', Defects: 'lower', ReWork: 'lower', CustRejections: 'lower',
  NumOfCustComplaints: 'lower', NumOfComplaintsResolved: 'higher', CustSatisLevel: 'higher', CostOfPoorQuality: 'lower',
  Water: 'lower', Minarals: 'lower', Wood: 'lower', WaterRecycling: 'higher', Waterreuse: 'higher', RainWaterHarvest: 'higher',
  NumofTreesPlanted: 'higher', TurnOver: 'higher', GrossProfit: 'higher',
};

/** The energy sources (column prefix) of the Energy Management section. */
const ENERGY_SOURCES = ['Electri', 'Solar', 'Wind', 'Fossil', 'Gas', 'Others'] as const;

/** The sub-heading of an energy source. */
function energyHeading(prefix: (typeof ENERGY_SOURCES)[number]): string {
  switch (prefix) {
    case 'Electri': return t('staff.milestoneDetails.basicInfo.energy.electrical.title', 'Electrical');
    case 'Solar': return t('staff.milestoneDetails.basicInfo.energy.solar.title', 'Solar');
    case 'Wind': return t('staff.milestoneDetails.basicInfo.energy.wind.title', 'Wind');
    case 'Fossil': return t('staff.milestoneDetails.basicInfo.energy.fossil.title', 'Fossil Fuel');
    case 'Gas': return t('staff.milestoneDetails.basicInfo.energy.gas.title', 'Gas');
    default: return t('staff.milestoneDetails.basicInfo.energy.others.title', 'Others');
  }
}

/** The "Measures Taken" field of several sections (one wording). */
function measuresTaken(): string {
  return t('staff.milestoneDetails.basicInfo.measuresTaken.label', 'Measures Taken (New technologies, new machines, new processes etc.)');
}

/** The "Basic Information" tab (ConsultancyBasicInformation), its sections, captions and order as on the old page. */
/** key: the section of the consultant's form in Admin → App Forms. */
export const BASIC_INFO_SECTIONS: { readonly key: string; readonly title: string; fields: BasicInfoField[] }[] = [
  {
    key: 'occupationalSafety',
    get title() { return t('staff.milestoneDetails.basicInfo.safety.title', 'Occupational (Workplace) Safety'); }, fields: [
      { field: 'NumOfAccedents', get label() { return t('staff.milestoneDetails.basicInfo.accidents.label', 'No. of accidents (incl. fatalities & disabilities caused, if any)'); } },
      { field: 'NumOfNearMisses', get label() { return t('staff.milestoneDetails.basicInfo.nearMisses.label', 'No. of near misses'); } },
      { field: 'ManHoursLast', get label() { return t('staff.milestoneDetails.basicInfo.manHoursLost.label', 'Man hours lost'); } },
      { field: 'LosttimeInjuryfreqRate', get label() { return t('staff.milestoneDetails.basicInfo.ltifr.label', 'Lost Time Injury Frequency Rate (LTIFR)'); } },
    ],
  },
  {
    key: 'measurementOfTimelyDelivery',
    get title() { return t('staff.milestoneDetails.basicInfo.delivery.title', 'Measurement of Timely Delivery'); }, fields: [
      { field: 'NumOfDeliveries', get label() { return t('staff.milestoneDetails.basicInfo.deliveries.label', 'Number of Deliveries'); } },
      { field: 'NumOfDeliveriesOntimeFull', get label() { return t('staff.milestoneDetails.basicInfo.otif.label', 'Number of Deliveries made On Time In Full (OTIF) per month'); } },
    ],
  },
  {
    key: 'plannedMaintenanceCalibration',
    get title() { return t('staff.milestoneDetails.basicInfo.maintenance.title', 'Planned Maintenance & Calibration'); }, fields: [
      { field: 'MeanTimeToRepair', get label() { return t('staff.milestoneDetails.basicInfo.mttr.label', 'Mean Time To Repair (MTTR)'); } },
      { field: 'MeanTimeBetweenFailure', get label() { return t('staff.milestoneDetails.basicInfo.mtbf.label', 'Mean Time Between Failure (MTBF)'); } },
    ],
  },
  {
    key: 'energyManagement',
    get title() { return t('staff.milestoneDetails.basicInfo.energy.title', 'Energy Management'); }, fields: [
      ...ENERGY_SOURCES.flatMap((prefix): BasicInfoField[] => [
        { field: `${prefix}Unit`, get label() { return t('staff.milestoneDetails.basicInfo.energy.unit.label', 'Unit'); }, half: true, get heading() { return energyHeading(prefix); } },
        { field: `${prefix}TotConsumpPer`, get label() { return t('staff.milestoneDetails.basicInfo.energy.share.label', '% of total consumption'); }, half: true },
      ]),
      { field: 'TotalCost', get label() { return t('staff.milestoneDetails.basicInfo.energy.totalCost.label', 'Total Cost'); } },
      { field: 'EnergyMgmtMeasuresTaken', get label() { return measuresTaken(); } },
    ],
  },
  {
    key: 'environmentManagement',
    get title() { return t('staff.milestoneDetails.basicInfo.environment.title', 'Environment Management'); }, fields: [
      { field: 'Cox', get label() { return t('staff.milestoneDetails.basicInfo.cox.label', 'COx (please mention unit)'); } },
      { field: 'Nox', get label() { return t('staff.milestoneDetails.basicInfo.nox.label', 'NOx (please mention unit)'); } },
      { field: 'Sox', get label() { return t('staff.milestoneDetails.basicInfo.sox.label', 'SOx (please mention unit)'); } },
      { field: 'SuspPertiMaterial', get label() { return t('staff.milestoneDetails.basicInfo.spm.label', 'Suspended Particulate Material (SPM)'); } },
      { field: 'TotSuspenSolid', get label() { return t('staff.milestoneDetails.basicInfo.tss.label', 'Total Suspended Solid (TSS)'); } },
      { field: 'BioChemOxyDemand', get label() { return t('staff.milestoneDetails.basicInfo.bod.label', 'Biochemical Oxygen Demand (BOD)'); } },
      { field: 'SolidWaste', get label() { return t('staff.milestoneDetails.basicInfo.solidWaste.label', 'Solid Waste (Kg/Month)'); } },
      { field: 'PlasticWaste', get label() { return t('staff.milestoneDetails.basicInfo.plasticWaste.label', 'Plastic Waste (Kg/Month)'); } },
      { field: 'Ewaste', get label() { return t('staff.milestoneDetails.basicInfo.eWaste.label', 'e-Waste (Kg/Month)'); } },
      { field: 'hazardWaste', get label() { return t('staff.milestoneDetails.basicInfo.hazardousWaste.label', 'Hazardous Waste (Kg/Month)'); } },
      { field: 'NoiseLevel', get label() { return t('staff.milestoneDetails.basicInfo.noise.label', 'Noise Level (dB)'); } },
      { field: 'EnviMgmtMeasuresTaken', get label() { return measuresTaken(); } },
    ],
  },
  {
    key: 'humanResourceManagement',
    get title() { return t('staff.milestoneDetails.basicInfo.hr.title', 'Human Resource Management'); }, fields: [
      { field: 'EmpEngagedInActivities', get label() { return t('staff.milestoneDetails.basicInfo.employeesEngaged.label', '% of employees engaged in improvement activities'); } },
      { field: 'NumOfSuggestions', get label() { return t('staff.milestoneDetails.basicInfo.suggestions.label', 'No. of suggestions received'); } },
      { field: 'HrmMeasuresTaken', get label() { return t('staff.milestoneDetails.basicInfo.hrMeasures.label', 'Measures Taken to develop human resources'); } },
    ],
  },
  {
    key: 'measurementAnalysis',
    get title() { return t('staff.milestoneDetails.basicInfo.analysis.title', 'Measurement & Analysis'); }, fields: [
      { field: 'Defects', get label() { return t('staff.milestoneDetails.basicInfo.defects.label', 'Defects (%)'); } },
      { field: 'ReWork', get label() { return t('staff.milestoneDetails.basicInfo.rework.label', 'Rework (%)'); } },
      { field: 'CustRejections', get label() { return t('staff.milestoneDetails.basicInfo.rejections.label', 'Customer Rejections (%)'); } },
      { field: 'NumOfCustComplaints', get label() { return t('staff.milestoneDetails.basicInfo.complaints.label', 'Number of Customer Complaints'); } },
      { field: 'NumOfComplaintsResolved', get label() { return t('staff.milestoneDetails.basicInfo.complaintsResolved.label', 'Customer Complaints resolved (%)'); } },
      { field: 'CustSatisLevel', get label() { return t('staff.milestoneDetails.basicInfo.satisfaction.label', 'Customer Satisfaction level (%)'); } },
      { field: 'CostOfPoorQuality', get label() { return t('staff.milestoneDetails.basicInfo.copq.label', 'Cost of Poor Quality (COPQ)'); } },
    ],
  },
  {
    key: 'naturalResourcesManagement',
    get title() { return t('staff.milestoneDetails.basicInfo.resources.title', 'Natural Resources Management'); }, fields: [
      { field: 'Water', get label() { return t('staff.milestoneDetails.basicInfo.water.label', 'Water (Litres)'); } },
      { field: 'Minarals', get label() { return t('staff.milestoneDetails.basicInfo.minerals.label', 'Minerals (Coal) (Kg)'); } },
      { field: 'Wood', get label() { return t('staff.milestoneDetails.basicInfo.wood.label', 'Wood (Kg)'); } },
      { field: 'NrmOthers', get label() { return t('staff.milestoneDetails.basicInfo.resourcesOthers.label', 'Others'); } },
      { field: 'WaterRecycling', get label() { return t('staff.milestoneDetails.basicInfo.waterRecycling.label', 'Water recycling (Litres)'); } },
      { field: 'Waterreuse', get label() { return t('staff.milestoneDetails.basicInfo.waterReuse.label', 'Water reuse (Litres)'); } },
      { field: 'RainWaterHarvest', get label() { return t('staff.milestoneDetails.basicInfo.rainWater.label', 'Rain water harvesting (Litres)'); } },
      { field: 'NumofTreesPlanted', get label() { return t('staff.milestoneDetails.basicInfo.trees.label', 'No. of Tree planted'); } },
      { field: 'NrmMeasuresTaken', get label() { return measuresTaken(); } },
    ],
  },
  {
    key: 'financialPerformance',
    get title() { return t('staff.milestoneDetails.basicInfo.finance.title', 'Financial Performance (Previous Financial Year)'); }, fields: [
      { field: 'TurnOver', get label() { return t('staff.milestoneDetails.basicInfo.turnover.label', 'Turnover'); } },
      { field: 'GrossProfit', get label() { return t('staff.milestoneDetails.basicInfo.grossProfit.label', 'Gross Profit'); } },
    ],
  },
];
