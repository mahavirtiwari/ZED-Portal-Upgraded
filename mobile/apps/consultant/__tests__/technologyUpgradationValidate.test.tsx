import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import type { FinancialAssistanceDetailsResponse } from '../src/models';
import { FakeServer, makeApp } from './helpers/harness';
import { SA_ID, tuAnswer, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

// 2026-12-02: the Technology Upgradation "Validate" dialog draws in UiHost, which wraps SaAppProvider in App.tsx;
// it called useSa() and threw "useSa outside SaAppProvider" as soon as it opened. It now gets the app from the page.

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

/** The same nesting as App.tsx: UiHost outside, the provider inside. */
function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'TechnologyUpgradation' }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const typer = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onChangeText === 'function')[0]!;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const flush = () => act(async () => new Promise<void>(resolve => setTimeout(resolve, 0)));

/** A Silver unit with its copy of the certificate to verify (no technologies). */
function details(): FinancialAssistanceDetailsResponse {
  return {
    Table1: [{ ZedId: ZED_ID, CertificationType: 'Silver' } as never],
    Table4: [{ Id: 7, ZedId: ZED_ID, Name: 'Copy of Certificate', PhotoId: 'cert.jpg', CertificationType: 'Silver', CreatedDate: '01/12/2026', TechnologyCode: null }],
    Table10: [],
  };
}

async function openPage() {
  const server = new FakeServer(req => (req.url.endsWith('FinancialAssistance/GetDetails') ? details() : { status: '1', message: 'Saved' }));
  const { app } = await makeApp(server);
  await app.saveDetails(tuAnswer(), SA_ID, ZED_ID);
  const r = render(app);
  await flush();
  expect(byTestId(r, 'tu-certificate')).toHaveLength(1);
  return { app, server, r };
}

/** View (enables Validate), then Validate. */
async function openValidate(r: R) {
  await act(async () => handler(r, 'tu-certificate-view').props.onPress());
  await flush();
  await act(async () => handler(r, 'tu-certificate-validate').props.onPress());
  await flush();
}

const validateRequests = (server: FakeServer) => server.requests.filter(q => q.url.endsWith('FinancialAssistance/ValidateEvidence'));

describe('Technology Upgradation: Validate a document', () => {
  beforeEach(() => {
    jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('opens the Verify Evidence dialog; Yes needs a photo; with it the evidence is sent and the document is validated', async () => {
    const { server, r } = await openPage();
    await openValidate(r);
    expect(byTestId(r, 'verify-dialog')).toHaveLength(1);
    expect(texts(r)).toContain('Verify Evidence');

    // Yes on a copy of the certificate asks for photos (the capturer and photo store passed in from the page).
    await act(async () => handler(r, 'verify-verified-Yes').props.onPress());
    expect(byTestId(r, 'verify-attachments')).toHaveLength(1);
    await act(async () => handler(r, 'verify-submit').props.onPress());
    await flush();
    expect(texts(r)).toContain('Please enter required details');
    expect(validateRequests(server)).toHaveLength(0);

    jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'verify-attachments-add').props.onPress());
    await flush();
    expect(byTestId(r, 'verify-attachments-photo')).toHaveLength(1);
    await act(async () => typer(r, 'verify-remarks').props.onChangeText('Checked against the original'));

    await act(async () => handler(r, 'verify-submit').props.onPress());
    await flush();
    const sent = validateRequests(server);
    expect(sent).toHaveLength(1);
    expect(sent[0]!.fields).toMatchObject({ Id: '7', ZedId: ZED_ID, CertificationType: 'Silver', IsVerified: 'Yes', Remarks: 'Checked against the original' });
    expect(sent[0]!.files).toHaveLength(1);
    expect(byTestId(r, 'verify-dialog')).toHaveLength(0);
    expect(texts(r)).toContain('Validated');
  });

  it('No needs remarks and no photo; the dialog reopens with what was saved', async () => {
    const { server, r } = await openPage();
    await openValidate(r);
    await act(async () => handler(r, 'verify-verified-No').props.onPress());
    expect(byTestId(r, 'verify-attachments')).toHaveLength(0);
    await act(async () => handler(r, 'verify-submit').props.onPress());
    await flush();
    expect(validateRequests(server)).toHaveLength(0);

    await act(async () => typer(r, 'verify-remarks').props.onChangeText('Name on the certificate does not match'));
    await act(async () => handler(r, 'verify-submit').props.onPress());
    await flush();
    const sent = validateRequests(server);
    expect(sent).toHaveLength(1);
    expect(sent[0]!.fields).toMatchObject({ IsVerified: 'No', Remarks: 'Name on the certificate does not match' });
    expect(sent[0]!.files ?? []).toHaveLength(0);

    // Edit opens the dialog again with the saved answer.
    await act(async () => handler(r, 'tu-certificate-validate').props.onPress());
    await flush();
    expect(byTestId(r, 'verify-dialog')).toHaveLength(1);
    expect(typer(r, 'verify-remarks').props.value).toBe('Name on the certificate does not match');
  });
});
