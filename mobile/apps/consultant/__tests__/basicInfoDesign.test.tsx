// 2026-12-04 (approved design, in the app's own teal): the inner page of a Basic Information section. One card per
// requirement (number badge -> green check, label with a red star, the unit chip taken from the label), one card per energy
// source (Unit + % of total consumption, "x of 2" -> check), the "Measures Taken" box (voice typing, n/500), Save section.
import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { basicInfoForSubmit, StackNavigator, UiHost, type FormDefinition } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { BUILT_IN_BASIC_INFO, CONSULTANT_BASIC_INFO } from '../src/forms';
import { basicInfoSection, Status, updatedBasicInfoStatus } from '../src/models';
import { unitTextKey } from '../src/screens/BasicInfoScreens';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp, section: string) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'BasicInfoSection', params: { section } }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const hosts = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const textOf = (r: R, id: string) => hosts(r, id).map(n => [n.props.children].flat().join(''))[0];
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().filter(x => typeof x === 'string' || typeof x === 'number').join(''));
const type = (r: R, key: string, v: string) => act(() => handler(r, `field-${key}`, 'onChangeText').props.onChangeText(v));

afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
  jest.restoreAllMocks();
});

async function openCase() {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(loginAnswer({ isOpenMeetingSubmitted: true }), SA_ID, ZED_ID);
  return app;
}

describe('Basic Information section: the approved design', () => {
  it('derives the unit chip from the label wording, none when the label names no unit', () => {
    const unit = (label: string, t = 'number') => unitTextKey({ label, type: t });
    expect(unit('Solid Waste (Kg/Month)')).toBe('basicInfo.unit.kgPerMonth');
    expect(unit('Wood (Kg)')).toBe('basicInfo.unit.kg');
    expect(unit('Water  (Litres)')).toBe('basicInfo.unit.litres');
    expect(unit('Noise Level (dB)')).toBe('basicInfo.unit.decibel');
    expect(unit('Defects (%)', 'decimal')).toBe('basicInfo.unit.percent');
    expect(unit('% of employees engaged in improvement activities')).toBe('basicInfo.unit.percent');
    expect(unit('Turnover (Rupees in Lakhs)')).toBe('basicInfo.unit.rupeesLakh');
    expect(unit('Total Cost')).toBe('basicInfo.unit.rupees');
    expect(unit('No. of near misses')).toBe('basicInfo.unit.count');
    expect(unit('Number of Deliveries')).toBe('basicInfo.unit.count');
    expect(unit('Mean Time To Repair (MTTR)')).toBeNull();
    expect(unit('COx (please mention unit)')).toBeNull();
    expect(unit('Unit', 'text')).toBeNull();
  });

  it('energy: summary, group cards with x of 2 then a check, the unit chips, the numbered cards and the 500 limit', async () => {
    const app = await openCase();
    const r = render(app, 'energyManagement');
    await act(async () => undefined);

    expect(texts(r)).toEqual(expect.arrayContaining(['Energy Management', '0 of 14 requirements captured', 'Every requirement is mandatory.', 'Nothing captured yet']));
    // Six energy sources, A. Electrical first.
    for (let i = 0; i < 6; i++) expect(hosts(r, `group-${i}`)).toHaveLength(1);
    expect(hosts(r, 'group-6')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['A. Electrical', 'F. Others']));
    expect(textOf(r, 'group-0-count')).toBe('0 of 2');
    // Each input with its small label and star; % of total consumption has the % chip, the Unit box none.
    expect(textOf(r, 'requirement-energyManagement.electrical.totalConsumptionPercentage-unit')).toBe('%');
    expect(hosts(r, 'requirement-energyManagement.electrical.unit-unit')).toHaveLength(0);
    expect(textOf(r, 'requirement-energyManagement.totalCost-unit')).toBe('Rs.');

    type(r, 'energyManagement.electrical.unit', 'kWh');
    expect(textOf(r, 'group-0-count')).toBe('1 of 2');
    type(r, 'energyManagement.electrical.totalConsumptionPercentage', '6a0.5');
    expect(hosts(r, 'group-0-count')).toHaveLength(0);
    expect(hosts(r, 'group-0-check')).toHaveLength(1);
    expect(app.details!.saBasicInformation!.energyManagement).toMatchObject({ electrical: { unit: 'kWh', totalConsumptionPercentage: '60.5' } });
    expect(texts(r)).toContain('2 of 14 requirements captured');

    // The cards outside a group are numbered 1, 2, …; an answer turns the number into a green check.
    expect(textOf(r, 'requirement-energyManagement.totalCost-number')).toBe('1');
    expect(textOf(r, 'requirement-energyManagement.measuresTaken-number')).toBe('2');
    type(r, 'energyManagement.totalCost', '12,000');
    expect(hosts(r, 'requirement-energyManagement.totalCost-number')).toHaveLength(0);
    expect(hosts(r, 'requirement-energyManagement.totalCost-check')).toHaveLength(1);
    expect(app.details!.saBasicInformation!.energyManagement.totalCost).toBe('12000');

    // Measures Taken: multi-line, counter, at most 500 characters.
    const box = hosts(r, 'field-energyManagement.measuresTaken')[0]!;
    expect(box.props).toMatchObject({ multiline: true, maxLength: 500 });
    expect(textOf(r, 'requirement-energyManagement.measuresTaken-counter')).toBe('0/500');
    type(r, 'energyManagement.measuresTaken', 'Solar panels');
    expect(textOf(r, 'requirement-energyManagement.measuresTaken-counter')).toBe('12/500');
    type(r, 'energyManagement.measuresTaken', 'x'.repeat(620));
    expect(textOf(r, 'requirement-energyManagement.measuresTaken-counter')).toBe('500/500');
    expect(app.details!.saBasicInformation!.energyManagement.measuresTaken).toHaveLength(500);

    // Every required label has its red star: 12 source inputs + Total Cost + Measures Taken.
    const stars = r.root.findAll(n => typeof n.type === 'string' && [n.props.children].flat().join('') === ' *');
    expect(stars).toHaveLength(14);
  });

  it('environment: the other headings are sub-section labels above numbered cards with their unit chips', async () => {
    const app = await openCase();
    const r = render(app, 'environmentManagement');
    await act(async () => undefined);
    expect(hosts(r, 'group-0')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['EMISSIONS', 'EFFLUENTS', 'SOLID WASTE & HAZARDOUS WASTE', 'NOISE LEVEL']));
    expect(textOf(r, 'requirement-environmentManagement.cox-number')).toBe('1');
    expect(textOf(r, 'requirement-environmentManagement.noiseLevel-number')).toBe('11');
    expect(textOf(r, 'requirement-environmentManagement.solidWaste-unit')).toBe('Kg/Month');
    expect(textOf(r, 'requirement-environmentManagement.noiseLevel-unit')).toBe('dB');
    expect(hosts(r, 'requirement-environmentManagement.cox-unit')).toHaveLength(0);
  });

  it('Save section marks the empty fields "Required", then completes the section once all are filled', async () => {
    const app = await openCase();
    const r = render(app, 'financialPerformance');
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Save section', 'Back']));
    expect(textOf(r, 'requirement-financialPerformance.turnover-unit')).toBe('Rs. lakh');

    await act(async () => handler(r, 'section-footer-proceed').props.onPress());
    expect(texts(r).filter(x => x === 'Required')).toHaveLength(2);
    expect(hosts(r, 'basic-info-section')).toHaveLength(1);

    type(r, 'financialPerformance.turnover', '120');
    // The error of a filled field goes; the other stays.
    expect(texts(r).filter(x => x === 'Required')).toHaveLength(1);
    type(r, 'financialPerformance.grossProfit', '12');
    expect(texts(r)).toContain('All requirements captured for this section.');
    await act(async () => handler(r, 'section-footer-proceed').props.onPress());
    expect(app.details!.saBasicInformation!.financialPerformance).toMatchObject({ turnover: '120', grossProfit: '12', status: { status: Status.COMPLETED } });
  });

  it("2026-12-23: milestone 3's own form: its added section with a note, the savings in rupees and their total", async () => {
    const app = await openCase();
    const def: FormDefinition = {
      ...BUILT_IN_BASIC_INFO,
      status: '1',
      version: 'm3',
      sections: [{ key: 'financialPerformance', label: 'Money' }, { key: 'sec_savings', label: 'Savings', help: 'What the unit saves in a year', custom: true }],
      fields: [
        ...BUILT_IN_BASIC_INFO.fields.filter(f => f.section === 'financialPerformance'),
        { key: 'cf_energy', label: 'Savings from energy cost', type: 'number', required: true, custom: true, section: 'sec_savings', order: 10, saving: true },
        { key: 'cf_ot', label: 'Savings from overtime', type: 'number', required: false, custom: true, section: 'sec_savings', order: 20, saving: true },
      ],
    };
    expect(app.basicInfoForm).toContain(CONSULTANT_BASIC_INFO + '@' + ZED_ID);
    await app.forms.refresh(app.basicInfoForm, async () => def);
    const r = render(app, 'sec_savings');
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['What the unit saves in a year', 'Total savings in a year', '₹ 0']));
    expect(texts(r)).not.toContain('Every requirement is mandatory.');
    expect(textOf(r, 'requirement-cf_energy-rupee')).toBe('₹');
    expect(hosts(r, 'requirement-cf_energy-unit')).toHaveLength(0);
    type(r, 'cf_energy', '420000');
    type(r, 'cf_ot', '180000');
    expect(texts(r)).toContain('₹ 6,00,000');
    await act(async () => handler(r, 'section-footer-proceed').props.onPress());
    const info = app.details!.saBasicInformation!;
    expect(basicInfoSection(info, 'sec_savings').status.status).toBe(Status.COMPLETED);
    // The sections of the form decide: the eight others are not waited for.
    info.shownSections = def.sections.map(s => s.key);
    expect(updatedBasicInfoStatus(info)).toBe(Status.IN_PROGRESS);
    basicInfoSection(info, 'financialPerformance').status.status = Status.COMPLETED;
    expect(updatedBasicInfoStatus(info)).toBe(Status.COMPLETED);
    // The status and the list of sections stay on the phone.
    const sent = basicInfoForSubmit(info).basicInformation as unknown as Record<string, unknown>;
    expect(sent.sectionStatus).toBeUndefined();
    expect(sent.shownSections).toBeUndefined();
  });

  it("an Admin's custom fields still render and save: a number as a card with its chip, a drop-down through the shared control", async () => {
    const app = await openCase();
    const def: FormDefinition = {
      ...BUILT_IN_BASIC_INFO,
      status: '1',
      version: 'custom-1',
      fields: [
        ...BUILT_IN_BASIC_INFO.fields,
        { key: 'cf_trees', label: 'No. of saplings distributed', type: 'number', required: true, custom: true, section: 'financialPerformance', order: 100 },
        { key: 'cf_audit', label: 'Audit type', type: 'dropdown', options: ['Internal', 'External'], required: true, custom: true, section: 'financialPerformance', order: 110 },
      ],
    };
    await app.forms.refresh(CONSULTANT_BASIC_INFO, async () => def);
    const r = render(app, 'financialPerformance');
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['0 of 4 requirements captured', 'No. of saplings distributed', 'Audit type']));
    expect(textOf(r, 'requirement-cf_trees-number')).toBe('3');
    expect(textOf(r, 'requirement-cf_trees-unit')).toBe('Nos.');
    expect(hosts(r, 'requirement-cf_audit')).toHaveLength(1);
    type(r, 'cf_trees', '40');
    expect(app.details!.saBasicInformation!.customAnswers).toMatchObject({ cf_trees: '40' });
    expect(hosts(r, 'requirement-cf_trees-check')).toHaveLength(1);
  });
});
