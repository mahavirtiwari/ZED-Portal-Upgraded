import { NetworkError } from '@zed/shared';
import { certificationDetailsOf, newBasicInformation, Status, type BasicInformation } from '../src/models';
import { queueNcProduct, queueNcRequirement } from '../src/sync/queue';
import { submitBasicInformation, submitNcRequirement, syncEvidence } from '../src/sync/submissions';
import { FakeServer, makeApp } from './helpers/harness';
import { legacyLoginResponse, legacyPhoto, ZED_ID, writeLegacyLoginRow, writeLegacyPhotoRows } from './helpers/legacyFixture';
import { memoryDb } from './helpers/sqljs';

async function signedIn(server: FakeServer) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  return app;
}

function info(app: Awaited<ReturnType<typeof signedIn>>): BasicInformation {
  return certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.basicInformation!;
}

describe('basic information (BasicInfoViewModel.handleDataSubmission)', () => {
  it('sends the basic information with the site photos as base64 (no assessor selfie), then each product\'s photos', async () => {
    const server = new FakeServer();
    const app = await signedIn(server);
    const b = info(app);
    b.productDetailsList = [
      { id: 'u1', productName: 'Widget', exported: 'No', productPhoto: legacyPhoto('ZEDRNTEST00011700000000003', 'e1.jpg'), productDescriptionPhoto: legacyPhoto('ZEDRNTEST00011700000000004', 'e2.jpg') },
    ];
    const r = await submitBasicInformation(app, 'Bronze', b);
    expect(r.status).toBe('1');
    const basic = server.last('SubmitBasicInformation')!;
    expect(basic.url).toBe('http://10.0.2.2:5106/mobileapi/msme/SubmitBasicInformation');
    expect(basic.json).toMatchObject({ userName: ZED_ID, certificationType: 'Bronze', version: '1.9', deviceInfo: { deviceId: 'test-device-1' } });
    const sent = basic.json!.basicInformation as BasicInformation;
    expect(sent.assessorSelfie).toBeUndefined(); // null is not sent (legacy Gson)
    expect(sent.siteExteriorPhotos[0]!.photo).toBe('BASE64-ZEDRNTEST00011700000000002');
    expect(sent.status).toBe('SUBMITTED');
    const photos = server.last('SubmitPhotos')!;
    expect(photos.fields).toMatchObject({ userName: ZED_ID, certificationType: 'Bronze' });
    expect(photos.files!.map(f => [f.name, f.fileName, f.type])).toEqual([
      ['files', 'ZEDRNTEST00011700000000003.jpg', 'image/*'],
      ['files', 'ZEDRNTEST00011700000000004.jpg', 'image/*'],
    ]);
    // The local copy keeps no base64.
    expect(info(app).siteExteriorPhotos[0]!.photo).toBeUndefined();
  });

  it('uploads the photos of the Admin repeating entries with the Basic Information photos (2026-11-16)', async () => {
    const server = new FakeServer();
    const app = await signedIn(server);
    const b = info(app);
    b.productDetailsList = [];
    b.formVersion = 'v1';
    b.customAnswers = { cf_machines: [{ c_name: 'Press', c_photo: [legacyPhoto('ZEDRNTEST00011700000000003', 'e1.jpg')] }] };
    b.customFields = { cf_machines: [{ c_name: 'Press', c_photo: ['ZEDRNTEST00011700000000003'] }] };
    expect((await submitBasicInformation(app, 'Bronze', b)).status).toBe('1');
    expect(server.last('SubmitBasicInformation')!.json!.customFields).toEqual({ cf_machines: [{ c_name: 'Press', c_photo: ['ZEDRNTEST00011700000000003'] }] });
    expect(server.last('SubmitPhotos')!.files!.map(f => f.fileName)).toEqual(['ZEDRNTEST00011700000000003.jpg']);
  });

  it('keeps the legacy messages', async () => {
    const refused = new FakeServer(() => ({ status: '0', errorMessage: 'Invalid Details.' }));
    const app = await signedIn(refused);
    expect((await submitBasicInformation(app, 'Bronze', info(app))).errorMessage).toBe('Error occurred while submitting basic info: Invalid Details.');

    const b: BasicInformation = { ...newBasicInformation(), siteExteriorPhotos: [legacyPhoto('missing', 'x.jpg')] };
    expect((await submitBasicInformation(app, 'Bronze', b)).errorMessage).toBe('Site photos missing, please capture again');
    // The applicant takes no selfie: basic information without one is sent (and refused here by the server's answer).
    const noSelfie: BasicInformation = { ...newBasicInformation(), siteExteriorPhotos: [legacyPhoto('ZEDRNTEST00011700000000002', 'a2.jpg')] };
    expect((await submitBasicInformation(app, 'Bronze', noSelfie)).errorMessage).toBe('Error occurred while submitting basic info: Invalid Details.');
  });

  it('rethrows "no answer" so the caller can queue it', async () => {
    const server = new FakeServer();
    const app = await signedIn(server);
    server.online = false;
    await expect(submitBasicInformation(app, 'Bronze', info(app))).rejects.toBeInstanceOf(NetworkError);
  });
});

describe('evidence sync (EvidencesActivity.onSyncClick)', () => {
  it('sends the basic information first when it is not yet SUBMITTED, then the evidence', async () => {
    const server = new FakeServer();
    const app = await signedIn(server);
    info(app).status = Status.IN_PROGRESS;
    const r = await syncEvidence(app, 'Bronze', '9501');
    expect(r.status).toBe('1');
    expect(server.requests.map(q => q.url.split('/').pop())).toEqual(['SubmitBasicInformation', 'SubmitEvidenceV2', 'SubmitEvidenceV2']);
    expect(info(app).status).toBe(Status.SUBMITTED);
  });
});

describe('non-conformance replies (NonConformanceViewModel)', () => {
  async function withNc(server: FakeServer) {
    const app = await signedIn(server);
    const c = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
    c.nc1Status = 1;
    c.activeNcDetails = {
      products: [{ id: undefined as never, productId: '7', productName: 'P', status: Status.COMPLETED, msmeRemarks: 'done', productPhoto: legacyPhoto('ZEDRNTEST00011700000000003', 'e1.jpg'), productDescriptionPhoto: legacyPhoto('ZEDRNTEST00011700000000004', 'e2.jpg') }],
      parameters: [
        { code: '1', id: '9101', label: 'Test Parameter One', requirements: [{ code: '1', id: '9201', status: Status.COMPLETED, msmeRemarks: 'fixed', photos: [legacyPhoto('ZEDRNTEST00011700000000001', 'a1.jpg')] }] },
      ],
    };
    return app;
  }

  it('sends a requirement reply per photo with its remarks (SubmitNcRequirement)', async () => {
    const server = new FakeServer();
    const app = await withNc(server);
    const req = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.activeNcDetails!.parameters![0]!.requirements![0]!;
    expect((await submitNcRequirement(app, 'Bronze', req)).status).toBe('1');
    const sent = server.last('SubmitNcRequirement')!;
    expect(sent.url).toBe('http://10.0.2.2:5106/mobileapi/msme/SubmitNcRequirement');
    expect(sent.fields).toMatchObject({ requirementId: '9201', requirementCode: '1', msmeRemarks: 'fixed', isFirst: 'true', isLast: 'true' });
    expect(sent.files![0]).toMatchObject({ name: 'file_data', fileName: 'a1.jpg' });
    expect(req.status).toBe(Status.SUBMITTED);
  });

  // 2026-12-15 (the user: "Applicant is closing the non-conformance but getting this error"): a photo deleted on the phone that
  // stayed in the list is left out; the reply goes with the photos still there.
  it('sends a requirement reply without a photo deleted from the phone, and drops it from the list', async () => {
    const server = new FakeServer();
    const app = await withNc(server);
    const req = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.activeNcDetails!.parameters![0]!.requirements![0]!;
    req.photos = [{ ...legacyPhoto('ZEDRNTEST00011700000000009', 'deleted.jpg'), photoPath: '/nowhere/deleted.jpg' }, ...req.photos!];
    await app.photos.delete('ZEDRNTEST00011700000000009');
    expect((await submitNcRequirement(app, 'Bronze', req)).status).toBe('1');
    const sent = server.last('SubmitNcRequirement')!;
    expect(sent.fields).toMatchObject({ isFirst: 'true', isLast: 'true' });
    expect(sent.files![0]).toMatchObject({ fileName: 'a1.jpg' });
    expect(req.photos!.map(p => p.photoId)).toEqual(['ZEDRNTEST00011700000000001']);
  });

  it('queues product and requirement replies made offline and sends them when back online', async () => {
    const server = new FakeServer();
    const app = await withNc(server);
    await queueNcProduct(app, 'Bronze', 0, 'P');
    await queueNcRequirement(app, 'Bronze', '9201', '1. Test Parameter One');
    server.online = false;
    expect((await app.queue.run({ userId: ZED_ID })).offline).toBe(true);
    server.online = true;
    const s = await app.queue.run({ userId: ZED_ID, force: true });
    expect(s.sent).toHaveLength(2);
    const product = server.last('SubmitNcProduct')!;
    expect(JSON.parse(product.fields!.productDetailsNc!)).toMatchObject({ productId: '7', productName: 'P', msmeRemarks: 'done', status: 'COMPLETED' });
    expect(JSON.parse(product.fields!.productDetailsNc!).productPhoto.photo).toBeUndefined();
    expect(product.files!.map(f => f.fileName)).toEqual(['ZEDRNTEST00011700000000003.jpg', 'ZEDRNTEST00011700000000004.jpg']);
  });
});

export { legacyLoginResponse };
