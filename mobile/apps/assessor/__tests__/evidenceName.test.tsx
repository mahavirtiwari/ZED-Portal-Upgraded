import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { EVIDENCE_NAME_MAX, StackNavigator, UiHost, evidenceNameTooLong, fitEvidenceName, photoCoordinates } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { EVIDENCE_SITE_TOUR, type AssessmentDetails } from '../src/models';
import { encodeTourComment, sectionsOf } from '../src/siteTour';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

// 2026-12-03 (the owner): "Please restrict evidence Name maximum by 100 character everywhere including all mobile app. Only for
// evidence name (picture captured name)".

function render(app: SaApp, name: string, params?: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name, params }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: ReactTestRenderer.ReactTestRenderer, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const flush = () => act(async () => new Promise<void>(resolve => setTimeout(resolve, 0)));

const SECTIONS = [{ id: 'gate', no: 1, title: 'Gate', hint: 'Name board', min: 1, max: 2, uploaded: 0 }];

describe('evidence names (shared rules)', () => {
  it('allows 100 characters, trimmed; an Admin-listed name is cut to fit', () => {
    expect(EVIDENCE_NAME_MAX).toBe(100);
    expect(evidenceNameTooLong(' ' + 'n'.repeat(100) + ' ')).toBe(false);
    expect(evidenceNameTooLong('n'.repeat(101))).toBe(true);
    expect(evidenceNameTooLong(null)).toBe(false);
    expect(fitEvidenceName('n'.repeat(140))).toHaveLength(100);
    expect(fitEvidenceName(undefined)).toBe('');
  });

  it('gives a photo coordinates on one line with 5 decimals, none without a fix', () => {
    expect(photoCoordinates('28.5685772', '77.2198576')).toBe('28.56858, 77.21986');
    expect(photoCoordinates('0', '0')).toBeNull();
    expect(photoCoordinates(null, '77.2')).toBeNull();
  });
});

describe('Add evidence and Add tour photo', () => {
  it('the evidence name box takes 100 characters with a live count; a long Admin-listed name is cut', async () => {
    const { app } = await makeApp(new FakeServer());
    await app.saveDetails(loginAnswer(), SA_ID, ZED_ID);
    const r = render(app, 'NewEvidence', { name: 'Fire safety certificate '.repeat(6) });
    await flush();
    const input = byTestId(r, 'evidence-name')[0]!;
    expect(input.props.maxLength).toBe(100);
    expect(input.props.value).toHaveLength(100);
    expect(texts(r)).toContain('100/100');
    await act(async () => handler(r, 'evidence-name', 'onChangeText').props.onChangeText('Boiler'));
    expect(texts(r)).toContain('6/100');
    // The "n/100 characters entered" toast comes 150 ms after typing.
    await act(async () => new Promise<void>(resolve => setTimeout(resolve, 200)));
    act(() => r.unmount());
  });

  it('a tour photo remark of an older photo longer than 100 characters must be shortened before it is saved again', async () => {
    const { app } = await makeApp(new FakeServer());
    await app.saveDetails(loginAnswer({ siteTourSections: SECTIONS } as Partial<AssessmentDetails>), SA_ID, ZED_ID);
    const sections = sectionsOf(app.details);
    const long = 'Vdbsnbsbz bxbdndnn vxbdk check '.repeat(5);
    await app.store.saveEvidence(app.userId, { photoId: 'p1', evidenceId: 'e1', photo: 'AAAA', type: EVIDENCE_SITE_TOUR, comment: encodeTourComment(sections, 'gate', long) });
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = render(app, 'NewSitePhoto', { evidenceId: 'e1' });
    await flush();
    expect(byTestId(r, 'site-photo-comment')[0]!.props.maxLength).toBe(100);
    await act(async () => handler(r, 'site-photo-submit').props.onPress());
    expect(alert).toHaveBeenLastCalledWith('', 'The photo remark can be at most 100 characters.', expect.anything(), expect.anything());
    await act(async () => handler(r, 'site-photo-comment', 'onChangeText').props.onChangeText('Name board'));
    await act(async () => handler(r, 'site-photo-submit').props.onPress());
    expect((await app.store.evidence(app.userId, 'e1'))?.comment).toBe('[Gate] Name board');
    alert.mockRestore();
  });
});
