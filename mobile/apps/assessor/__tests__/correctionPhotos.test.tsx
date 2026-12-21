import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, type Capturer, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { fieldOf } from '../src/screens/CorrectionsScreen';
import { FakeServer, makeApp } from './helpers/harness';
import { SA_ID, ZED_ID } from './helpers/fixtures';

/** The screen's camera: every capture is recorded with its source and answers the next photo. */
let mockShot = 0;
const mockCapture = jest.fn(async (_source: string) => {
  mockShot++;
  return { photoId: `ZEDRNLA0117000000000${mockShot}`, photoPath: `/data/user/0/app/files/s${mockShot}.jpg`, timeStamp: 'Dec 21, 2026 10:00 AM', isPdf: false } as PhotoData;
});
jest.mock('../src/photo/capture', () => ({
  ...jest.requireActual('../src/photo/capture'),
  useSaPhotoCapture: (): Capturer => ({ capture: mockCapture as unknown as Capturer['capture'], coords: null }),
}));

jest.setTimeout(60000);

/**
 * 2026-12-21 (the user: own photo fields can be "Validation required"): a photo field the agency sent back is corrected in the
 * ZED SA app with new camera photos (at most the field's number), sent to SA/SubmitFormCorrectionPhotos; typed corrections are
 * unchanged.
 */
const photoCorrection = {
  zedId: ZED_ID, certificationType: 'Silver', form: 'assessor.basicInfo', key: 'cf_board', label: 'Display board', type: 'photo',
  help: null, options: null, remarks: 'Board not visible', value: '1 photo', maxItems: 2,
};
const typedCorrection = {
  zedId: ZED_ID, certificationType: 'Silver', form: 'assessor.basicInfo', key: 'cf_machines', label: 'Machines on the floor', type: 'number',
  help: null, options: null, remarks: 'Count again', value: '12',
};

type R = ReactTestRenderer.ReactTestRenderer;

function render(app: SaApp): R {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Corrections' }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const settle = () =>
  act(async () => {
    for (let i = 0; i < 20; i++) await Promise.resolve();
  });
const pressables = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function');
const hosts = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const texts = (r: R) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => [n.props.children].flat().filter((c: unknown) => typeof c === 'string' || typeof c === 'number').join(''))
    .filter(t => t !== '');

async function openWith(answer: (url: string) => unknown) {
  let sentOnce = false;
  const server = new FakeServer(req => {
    if (req.url.endsWith('/FormCorrections')) return { status: '1', corrections: sentOnce ? [typedCorrection] : [photoCorrection, typedCorrection] };
    const a = answer(req.url);
    if (req.url.endsWith('/SubmitFormCorrectionPhotos') && (a as { status?: string }).status === '1') sentOnce = true;
    return a;
  });
  const { app } = await makeApp(server);
  await app.signedInAs({ assessorId: SA_ID } as never, []);
  const r = render(app);
  await settle();
  return { server, app, r };
}

beforeEach(() => {
  mockShot = 0;
  mockCapture.mockClear();
});

describe('photo fields the agency sent back (2026-12-21)', () => {
  it('takes new photos with the camera only, at most the field\'s number', async () => {
    const { r } = await openWith(() => ({ status: '1' }));
    expect(texts(r)).toEqual(expect.arrayContaining(['Display board', 'Agency: Board not visible', 'New photos (camera)']));
    expect(hosts(r, 'field-cf_board-photos')).toHaveLength(1);
    // The typed correction keeps its text box.
    expect(hosts(r, 'field-cf_machines-photos')).toHaveLength(0);

    await act(async () => pressables(r, 'field-cf_board-photos-add')[0]!.props.onPress());
    await settle();
    await act(async () => pressables(r, 'field-cf_board-photos-add')[0]!.props.onPress());
    await settle();
    expect(mockCapture.mock.calls.map(c => c[0])).toEqual(['camera', 'camera']);
    expect(hosts(r, 'field-cf_board-photos-photo')).toHaveLength(2);
    // Full: no Add any more.
    expect(pressables(r, 'field-cf_board-photos-add')).toHaveLength(0);
  });

  it('asks for a photo, then sends them as one multipart request to SubmitFormCorrectionPhotos', async () => {
    const { server, r } = await openWith(url => (url.endsWith('/SubmitFormCorrectionPhotos') ? { status: '1', photoIds: ['ag-1'] } : { status: '1' }));
    await act(async () => pressables(r, 'correction-cf_board-send')[0]!.props.onPress());
    await settle();
    expect(server.last('/SubmitFormCorrectionPhotos')).toBeUndefined();
    expect(texts(r)).toContain('Please take at least one photo with the camera.');

    await act(async () => pressables(r, 'field-cf_board-photos-add')[0]!.props.onPress());
    await settle();
    await act(async () => pressables(r, 'correction-cf_board-send')[0]!.props.onPress());
    await settle();
    const sent = server.last('/SubmitFormCorrectionPhotos')!;
    expect(sent.url).toContain('/mobileapi/SA/SubmitFormCorrectionPhotos');
    expect(sent.fields).toMatchObject({ saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', form: 'assessor.basicInfo', key: 'cf_board' });
    expect(sent.files!.map(f => [f.name, f.fileName, f.type])).toEqual([['files', 'ZEDRNLA01170000000001.jpg', 'image/jpeg']]);
    expect(server.last('/SubmitFormCorrection')).toBeUndefined();
    // Sent: the list is asked again and the photo correction is gone.
    expect(pressables(r, 'correction-cf_board-send')).toHaveLength(0);
    expect(pressables(r, 'correction-cf_machines-send').length).toBeGreaterThan(0);
  });

  it('shows the server\'s refusal', async () => {
    const { server, r, app } = await openWith(url =>
      url.endsWith('/SubmitFormCorrectionPhotos') ? { status: '0', errorMessage: 'Display board: a photo is not a JPEG or PNG image.' } : { status: '1' });
    await act(async () => pressables(r, 'field-cf_board-photos-add')[0]!.props.onPress());
    await settle();
    await act(async () => pressables(r, 'correction-cf_board-send')[0]!.props.onPress());
    await settle();
    expect(server.last('/SubmitFormCorrectionPhotos')).toBeDefined();
    expect(texts(r)).toContain('Display board: a photo is not a JPEG or PNG image.');
    expect(pressables(r, 'correction-cf_board-send').length).toBeGreaterThan(0);
    expect(await app.submitFormCorrectionPhotos(photoCorrection, [])).toBe('Display board: a photo is not a JPEG or PNG image.');
  });

  it('draws a photo correction as a photo field of 1 to 5 photos', () => {
    expect(fieldOf(photoCorrection)).toEqual(expect.objectContaining({ type: 'photo', maxItems: 2, required: true }));
    expect(fieldOf({ ...photoCorrection, maxItems: 9 }).maxItems).toBe(5);
    expect(fieldOf({ ...photoCorrection, maxItems: undefined }).maxItems).toBe(1);
    expect(fieldOf(typedCorrection).maxItems).toBeUndefined();
  });
});
