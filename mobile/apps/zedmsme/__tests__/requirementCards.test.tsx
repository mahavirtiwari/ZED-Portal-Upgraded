import React from 'react';
import { StyleSheet } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { ncCheckpoints, requirementNo } from '../src/components/RequirementCard';
import { certificationDetailsOf, Status, type Option, type Requirement } from '../src/models';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/**
 * 2026-12-20 (approved design msme-app-requirements-design.html; the user: "only 2 requirements are there, and further sub
 * requirement means checkpoints"): each requirement once with its number and name and its checkpoints inside it, on
 * Certification Requirements and the NC screens; on the NC screens only the checkpoints the round raised ("All checkpoints are
 * not need to show"), all of them when the server did not say which.
 */
async function signedInApp() {
  const dbs = { loginDb: await memoryDb(), mediaDb: await memoryDb() };
  await writeLegacyLoginRow(dbs.loginDb, 'PW');
  await writeLegacyPhotoRows(dbs.mediaDb);
  const server = new FakeServer(req => (req.url.includes('/Msme/AppNcHelp') ? { status: '1', help: { certification: 'Bronze', ncCount: 0, requirements: [] } } : { status: '1' }));
  const { app } = await makeApp(server, dbs);
  await app.offlineLogin(ZED_ID, 'PW');
  return app;
}

function render(app: MsmeApp, name: string, params?: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name, params }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const settle = () =>
  act(async () => {
    for (let i = 0; i < 6; i++) await Promise.resolve();
  });

const nodes = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const pressables = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function');
/** The strings on screen, one per text node (host Text elements only, so each shows once). */
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => [n.props.children].flat().filter((c: unknown) => typeof c === 'string' || typeof c === 'number').join(''))
    .filter(t => t !== '');
const count = (list: string[], text: string) => list.filter(t => t === text).length;

const bronze = (app: MsmeApp) => certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;

const option = (id: string, label: string, extra: Partial<Option> = {}): Option => ({ id, code: id, label, ...extra });

describe('Requirement cards (2026-12-20)', () => {
  it('certification requirements: each requirement once, its name, its numbered checkpoints and sub-points, and a filled Open PDF', async () => {
    const app = await signedInApp();
    const parameter = bronze(app).parameters![0]!;
    parameter.requirements = [
      {
        id: '9201',
        code: '1',
        label: 'Organisation structure and responsibilities are defined',
        options: [
          option('1', 'Organisation chart is approved'),
          option('2', 'Responsibilities are communicated', { subOptions: [option('21', 'Notice board'), option('22', 'Induction')] }),
        ],
      },
      { id: '9202', code: '2', label: 'Legal compliance is maintained', options: [option('3', 'Licences are valid')] },
    ];
    const r = render(app, 'CertificationRequirements', { certificationType: 'Bronze' });
    const all = texts(r);
    expect(count(all, '1.1')).toBe(1);
    expect(count(all, '1.2')).toBe(1);
    expect(all).toEqual(expect.arrayContaining([
      'Organisation structure and responsibilities are defined',
      'Legal compliance is maintained',
      'Checkpoints (2)',
      'Checkpoints (1)',
      'Organisation chart is approved',
      'Responsibilities are communicated',
      'Notice board',
      'Induction',
    ]));
    expect(nodes(r, 'requirement-9201')).toHaveLength(1);
    expect(nodes(r, 'checkpoint-1')).toHaveLength(1);
    expect(nodes(r, 'checkpoint-3')).toHaveLength(1);

    // The user: "Only you put color in the open PDF".
    const pdf = pressables(r, 'requirements-pdf')[0]!;
    const style = StyleSheet.flatten(typeof pdf.props.style === 'function' ? pdf.props.style({ pressed: false }) : pdf.props.style);
    expect(style.backgroundColor).toBe('#39a7a0');
    const label = pdf.findAll(n => (n.type as unknown) === 'Text')[0]!;
    const labelStyle = StyleSheet.flatten(label.props.style);
    expect(String(labelStyle.color)).toMatch(/^#fff(fff)?$/i);
    expect(labelStyle.fontWeight).toBe('bold');
  });

  it('certification requirements from an older server (no name): the number and the checkpoints, nothing lost', async () => {
    const app = await signedInApp();
    bronze(app).parameters![0]!.requirements = [{ id: '9201', code: '1', options: [option('1', 'Organisation chart is approved')] }];
    const r = render(app, 'CertificationRequirements', { certificationType: 'Bronze' });
    const all = texts(r);
    expect(count(all, '1.1')).toBe(1);
    expect(all).toContain('Organisation chart is approved');
  });

  /** NC 1 on two requirements: 1.1 raised on checkpoint 1 only (open), 1.2 without the server's flags (answered). */
  function withNc(app: MsmeApp) {
    const r1: Requirement = {
      id: '9301',
      code: '1',
      label: 'Organisation structure and responsibilities are defined',
      assessorRemarks: 'Chart not approved',
      options: [option('1', 'Organisation chart is approved', { ncRaised: true }), option('2', 'Responsibilities are communicated')],
    };
    const r2: Requirement = {
      id: '9302',
      code: '2',
      label: 'Legal compliance is maintained',
      status: Status.SUBMITTED,
      options: [option('3', 'Licences are valid'), option('4', 'Renewals are reviewed')],
    };
    bronze(app).activeNcDetails = { products: [], parameters: [{ id: '41', code: '1', label: 'Service 1', requirements: [r1, r2] }], sitePhotosSubmitted: true };
  }

  it('NC list: the requirement cards with Open / Submitted, only the raised checkpoints, and View NC opens the requirement', async () => {
    const app = await signedInApp();
    withNc(app);
    const r = render(app, 'NcDetails', { certificationType: 'Bronze', isSurveillance: false });
    const all = texts(r);
    expect(all).toContain('1. Service 1');
    expect(count(all, '1.1')).toBe(1);
    expect(count(all, '1.2')).toBe(1);
    expect(all).toContain('Organisation structure and responsibilities are defined');
    // 1.1: the raised checkpoint only, with its own number.
    expect(nodes(r, 'checkpoint-1')).toHaveLength(1);
    expect(nodes(r, 'checkpoint-2')).toHaveLength(0);
    expect(all).not.toContain('Responsibilities are communicated');
    expect(all).toContain('Checkpoints (1)');
    // 1.2: not marked by the server: every checkpoint.
    expect(nodes(r, 'checkpoint-3')).toHaveLength(1);
    expect(nodes(r, 'checkpoint-4')).toHaveLength(1);
    expect(nodes(r, 'nc-chip-open')).toHaveLength(1);
    expect(nodes(r, 'nc-chip-submitted')).toHaveLength(1);
    expect(count(all, 'View NC')).toBe(2);
    // One requirement still open: no close yet.
    expect(pressables(r, 'nc-close')).toHaveLength(0);

    await act(async () => pressables(r, 'nc-requirement-9301')[0]!.props.onPress());
    await settle();
    expect(nodes(r, 'nc-requirement').length).toBeGreaterThan(0);
  });

  it('NC requirement: the card at the top with only the raised checkpoints, then the remarks, photos and submit as before', async () => {
    const app = await signedInApp();
    withNc(app);
    const r = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9301', elementName: 'Service 1', elementCode: '1', sectionCode: '1' });
    await settle();
    const all = texts(r);
    expect(nodes(r, 'nc-requirement-card')).toHaveLength(1);
    expect(count(all, '1.1')).toBe(1);
    expect(all).toContain('Organisation structure and responsibilities are defined');
    expect(nodes(r, 'checkpoint-1')).toHaveLength(1);
    expect(nodes(r, 'checkpoint-2')).toHaveLength(0);
    expect(all).toContain('Chart not approved');
    expect(pressables(r, 'nc-submit').length).toBeGreaterThan(0);
  });

  it('NC requirement without the server flags: every checkpoint of the requirement', async () => {
    const app = await signedInApp();
    withNc(app);
    const r = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9302', elementName: 'Service 1', elementCode: '1', sectionCode: '1' });
    await settle();
    expect(nodes(r, 'checkpoint-3')).toHaveLength(1);
    expect(nodes(r, 'checkpoint-4')).toHaveLength(1);
  });

  it('numbers and the checkpoints to show', () => {
    expect(requirementNo('1', '2', 0)).toBe('1.2');
    expect(requirementNo('3', '02', 0)).toBe('3.2');
    expect(requirementNo('3', ' A ', 0)).toBe('3.A');
    expect(requirementNo('4', null, 2)).toBe('4.3');
    const options = [option('1', 'a'), option('2', 'b', { ncRaised: true }), option('3', 'c', { ncRaised: true })];
    expect(ncCheckpoints(options).map(x => [x.option.id, x.no])).toEqual([['2', 2], ['3', 3]]);
    expect(ncCheckpoints([option('1', 'a'), option('2', 'b', { ncRaised: false })]).map(x => x.no)).toEqual([1, 2]);
    expect(ncCheckpoints(null)).toEqual([]);
  });
});
