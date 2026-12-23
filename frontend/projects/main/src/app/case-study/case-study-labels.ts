import { t } from '../content/page-text';
import type { CaseStudyFigure, CaseStudyGroupView } from './case-study.api';
import type { CaseStudyIconName } from './case-study-parts';

/** The names of the case study's figure groups, figures, charts and energy sources (Admin → Texts, page "Case study"). */

export function groupTitle(key: string): string {
  switch (key) {
    case 'safety': return t('common.caseStudy.group.safety', 'Workplace safety');
    case 'delivery': return t('common.caseStudy.group.delivery', 'On-time in-full deliveries (OTIF)');
    case 'maintenance': return t('common.caseStudy.group.maintenance', 'Maintenance');
    case 'energy': return t('common.caseStudy.group.energy', 'Energy mix and cost');
    case 'environment': return t('common.caseStudy.group.environment', 'Environment');
    case 'hr': return t('common.caseStudy.group.hr', 'People');
    case 'quality': return t('common.caseStudy.group.quality', 'Quality');
    case 'resources': return t('common.caseStudy.group.resources', 'Natural resources');
    case 'finance': return t('common.caseStudy.group.finance', 'Business (previous financial year)');
    default: return key;
  }
}

const GROUP_ICONS: Record<string, CaseStudyIconName> = {
  safety: 'shield', delivery: 'truck', maintenance: 'wrench', energy: 'bulb', environment: 'leaf', hr: 'people', quality: 'medal', resources: 'drop', finance: 'rupee', savings: 'rupee',
};
export const groupIcon = (key: string): CaseStudyIconName => GROUP_ICONS[key] ?? 'chart';

export function figureLabel(key: string): string {
  switch (key) {
    case 'NumOfAccedents': return t('common.caseStudy.figure.accidents', 'Accidents');
    case 'NumOfNearMisses': return t('common.caseStudy.figure.nearMisses', 'Near misses');
    case 'ManHoursLast': return t('common.caseStudy.figure.manHoursLost', 'Man hours lost');
    case 'LosttimeInjuryfreqRate': return t('common.caseStudy.figure.ltifr', 'Lost Time Injury Frequency Rate (LTIFR)');
    case 'NumOfDeliveriesOntimeFull': return t('common.caseStudy.figure.otif', 'Deliveries on time in full (OTIF) per month');
    case 'MeanTimeToRepair': return t('common.caseStudy.figure.mttr', 'Mean time to repair (MTTR)');
    case 'MeanTimeBetweenFailure': return t('common.caseStudy.figure.mtbf', 'Mean time between failures (MTBF)');
    case 'EnergyMix': return t('common.caseStudy.figure.energyMix', 'Energy mix (share of each source)');
    case 'SolarTotConsumpPer': return t('common.caseStudy.figure.solar', 'Solar, % of total consumption');
    case 'TotalCost': return t('common.caseStudy.figure.energyCost', 'Total energy cost');
    case 'Cox': return t('common.caseStudy.figure.cox', 'COx');
    case 'Nox': return t('common.caseStudy.figure.nox', 'NOx');
    case 'Sox': return t('common.caseStudy.figure.sox', 'SOx');
    case 'SuspPertiMaterial': return t('common.caseStudy.figure.spm', 'Suspended particulate material (SPM)');
    case 'TotSuspenSolid': return t('common.caseStudy.figure.tss', 'Total suspended solid (TSS)');
    case 'BioChemOxyDemand': return t('common.caseStudy.figure.bod', 'Biochemical oxygen demand (BOD)');
    case 'SolidWaste': return t('common.caseStudy.figure.solidWaste', 'Solid waste (kg/month)');
    case 'PlasticWaste': return t('common.caseStudy.figure.plasticWaste', 'Plastic waste (kg/month)');
    case 'Ewaste': return t('common.caseStudy.figure.eWaste', 'e-Waste (kg/month)');
    case 'hazardWaste': return t('common.caseStudy.figure.hazardousWaste', 'Hazardous waste (kg/month)');
    case 'NoiseLevel': return t('common.caseStudy.figure.noise', 'Noise level (dB)');
    case 'EmpEngagedInActivities': return t('common.caseStudy.figure.employeesEngaged', 'Employees in improvement activities (%)');
    case 'NumOfSuggestions': return t('common.caseStudy.figure.suggestions', 'Suggestions received');
    case 'Defects': return t('common.caseStudy.figure.defects', 'Defects (%)');
    case 'ReWork': return t('common.caseStudy.figure.rework', 'Rework (%)');
    case 'CustRejections': return t('common.caseStudy.figure.rejections', 'Customer rejections (%)');
    case 'NumOfCustComplaints': return t('common.caseStudy.figure.complaints', 'Customer complaints');
    case 'NumOfComplaintsResolved': return t('common.caseStudy.figure.complaintsResolved', 'Complaints resolved (%)');
    case 'CustSatisLevel': return t('common.caseStudy.figure.satisfaction', 'Customer satisfaction (%)');
    case 'CostOfPoorQuality': return t('common.caseStudy.figure.copq', 'Cost of poor quality (COPQ)');
    case 'Water': return t('common.caseStudy.figure.water', 'Water (litres)');
    case 'Minarals': return t('common.caseStudy.figure.minerals', 'Minerals (coal) (kg)');
    case 'Wood': return t('common.caseStudy.figure.wood', 'Wood (kg)');
    case 'NrmOthers': return t('common.caseStudy.figure.resourcesOthers', 'Other resources');
    case 'WaterRecycling': return t('common.caseStudy.figure.waterRecycling', 'Water recycled (litres)');
    case 'Waterreuse': return t('common.caseStudy.figure.waterReuse', 'Water reused (litres)');
    case 'RainWaterHarvest': return t('common.caseStudy.figure.rainWater', 'Rain water harvested (litres)');
    case 'NumofTreesPlanted': return t('common.caseStudy.figure.trees', 'Trees planted');
    case 'TurnOver': return t('common.caseStudy.figure.turnover', 'Turnover');
    case 'GrossProfit': return t('common.caseStudy.figure.grossProfit', 'Gross profit');
    default: return key;
  }
}

export function chartLabel(chart: string): string {
  switch (chart) {
    case 'bars': return t('common.caseStudy.chart.bars', 'Paired bars');
    case 'gauge': return t('common.caseStudy.chart.gauge', 'Gauge');
    case 'share': return t('common.caseStudy.chart.share', 'Share bar');
    case 'table': return t('common.caseStudy.chart.table', 'Table only');
    default: return chart;
  }
}

export function sourceLabel(source: string): string {
  switch (source) {
    case 'Electri': return t('common.caseStudy.source.electrical', 'Electrical (grid)');
    case 'Solar': return t('common.caseStudy.source.solar', 'Solar');
    case 'Wind': return t('common.caseStudy.source.wind', 'Wind');
    case 'Fossil': return t('common.caseStudy.source.fossil', 'Fossil fuel');
    case 'Gas': return t('common.caseStudy.source.gas', 'Gas');
    case 'Others': return t('common.caseStudy.source.others', 'Others');
    default: return source;
  }
}

/** The fixed colour slot of each energy source (the categorical order; a source keeps its colour whatever else is shown). */
export const SOURCE_SLOT: Record<string, number> = { Electri: 1, Solar: 2, Wind: 3, Fossil: 4, Gas: 5, Others: 6 };

/** 2026-12-23: a figure's or group's name: the Admin's own (App Forms) when it has one. */
export const labelOf = (f: Pick<CaseStudyFigure, 'key' | 'label'>): string => f.label || figureLabel(f.key);
export const groupName = (g: Pick<CaseStudyGroupView, 'key' | 'label'>): string => g.label || groupTitle(g.key);
