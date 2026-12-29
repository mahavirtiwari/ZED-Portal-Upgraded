import { certificationDetailsOf, evidencesOf, normalizeNcDetails, setNcDetails, Status, updateCertificationDetails, type MsmeStatus, type NcDetails } from '../src/models';
import { queueBasicInfo, queueNcRequirement, queueOutstanding } from '../src/sync/queue';
import { clearSubmitted, markNcAnswered } from '../src/sync/submitted';
import { deletedFiles, FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { ASSOCIATED_ID, legacyPhoto, writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

/**
 * 2026-12-30 (the user, rule 45): "Whatever submitted should be there on the web portal, and nothing should be on mobile after
 * submission." The phone's copies and what still waits to be sent are removed once the application is submitted, here or from another
 * phone; before that, and while an NC is open, nothing is removed.
 */
const REFUSED = 'Your application is already submitted. This document was not sent.';
const ALL_PHOTOS = [1, 2, 3, 4].map(n => `ZEDRNTEST0001170000000000${n}`);
const NC_PHOTO = 'ZEDRNTEST00011700000000009';

async function phone(answer: unknown = { status: '1' }) {
  deletedFiles.length = 0;
  const server = new FakeServer(req => (req.url.endsWith('SubmitEvidenceV2') ? answer : { status: '1' }));
  const dbs = { loginDb: await memoryDb(), mediaDb: await memoryDb() };
  await writeLegacyLoginRow(dbs.loginDb, 'PW');
  await writeLegacyPhotoRows(dbs.mediaDb);
  const { app } = await makeApp(server, dbs);
  await app.offlineLogin(ZED_ID, 'PW');
  const status = app.user!.MsmeDetails!.msmeStatus!;
  const bronze = certificationDetailsOf(status, 'Bronze')!;
  bronze.status = 1;
  const photosLeft = async (ids = ALL_PHOTOS) => (await Promise.all(ids.map(id => app.photos.get(id)))).filter(Boolean).length;
  const jobs = async () => (await app.queue.list(ZED_ID)).map(j => j.kind);
  return { server, dbs, app, status, bronze, photosLeft, jobs };
}

type Phone = Awaited<ReturnType<typeof phone>>;
const serverSays = (p: Phone, bronze: Record<string, unknown>) =>
  updateCertificationDetails(p.status, { bronze: { ...p.bronze, ...bronze } } as unknown as MsmeStatus);

async function expectNothingLeft(p: Phone) {
  expect(await p.jobs()).toEqual([]);
  expect(p.bronze.basicInformation).toBeNull();
  expect(evidencesOf(p.bronze).flatMap(e => e.photos ?? [])).toEqual([]);
  expect(evidencesOf(p.bronze).some(e => e.status === Status.COMPLETED)).toBe(false);
  expect(await p.photosLeft()).toBe(0);
  expect(deletedFiles.map(f => f.split('/').pop()).sort()).toEqual(['a1.jpg', 'a2.jpg', 'e1.jpg', 'e2.jpg']);
  // Also in what is stored, after the app is closed and opened again.
  const { app: again } = await makeApp(p.server, p.dbs);
  await again.offlineLogin(ZED_ID, 'PW');
  expect(certificationDetailsOf(again.user?.MsmeDetails?.msmeStatus, 'Bronze')!.basicInformation).toBeNull();
  expect(await queueOutstanding(again)).toBe(0);
}

/** The NC round 1 opened on this phone with a reply saved offline. */
async function withNcReply(p: Phone) {
  p.bronze.status = 2;
  p.bronze.nc1Status = 1;
  const photo = { ...legacyPhoto(NC_PHOTO, 'nc.jpg'), photo: 'B64', associatedId: ASSOCIATED_ID };
  await p.app.photos.insert(photo);
  setNcDetails(
    p.bronze,
    normalizeNcDetails({
      status: '1',
      products: [],
      parameters: [{ id: '41', code: '1', label: 'Leadership', requirements: [{ id: '9301', code: '1', status: Status.COMPLETED, msmeRemarks: 'fixed', photos: [photo] }] }],
    } as unknown as NcDetails),
  );
  await p.app.persist();
  await queueNcRequirement(p.app, 'Bronze', '9301', '1. Leadership');
}

describe('nothing stays on the phone after the submission', () => {
  it('before the Final Submit everything stays and the document waits to be sent', async () => {
    const p = await phone();
    serverSays(p, { status: 1 });
    expect(await queueOutstanding(p.app)).toBe(1);
    expect(await p.jobs()).toEqual(['evidence']);
    expect(p.bronze.basicInformation).not.toBeNull();
    expect(await p.photosLeft()).toBe(4);
    expect(deletedFiles).toEqual([]);
  });

  it('submitted from this phone: copies, photos and waiting items are removed', async () => {
    const p = await phone();
    await queueOutstanding(p.app);
    await queueBasicInfo(p.app, 'Bronze');
    p.bronze.finalSubmitDone = true;
    await clearSubmitted(p.app);
    await expectNothingLeft(p);
  });

  it('submitted from another phone: the old document is removed at the next refresh and never sent', async () => {
    const p = await phone();
    await queueOutstanding(p.app);
    serverSays(p, { status: 2 });
    await queueOutstanding(p.app);
    await p.app.queue.run({ userId: ZED_ID, force: true });
    expect(p.server.requests).toEqual([]);
    await expectNothingLeft(p);
  });

  it('refused as already submitted: the reason is told once and the document is removed', async () => {
    const p = await phone({ status: '0', errorMessage: REFUSED });
    await queueOutstanding(p.app);
    const run = await p.app.queue.run({ userId: ZED_ID, force: true });
    expect(run.failed.map(j => j.lastError)).toEqual([REFUSED]);
    await expectNothingLeft(p);
  });

  it('refused for another reason: the document stays, with the reason', async () => {
    const p = await phone({ status: '0', errorMessage: 'This file is damaged.' });
    await queueOutstanding(p.app);
    await p.app.queue.run({ userId: ZED_ID, force: true });
    expect((await p.app.queue.list(ZED_ID)).map(j => [j.kind, j.status, j.lastError])).toEqual([['evidence', 'failed', 'This file is damaged.']]);
    expect(await p.photosLeft()).toBe(4);
  });

  it('a new application of the level (renewal, or again after a rejection) starts empty and open', async () => {
    const p = await phone();
    p.bronze.finalSubmitDone = true;
    serverSays(p, { status: 3 });
    await clearSubmitted(p.app);
    expect(p.bronze.parameters).not.toBeNull();
    serverSays(p, { status: 1 });
    expect(p.bronze).toMatchObject({ status: 1, finalSubmitDone: false, basicInformation: null, parameters: null });
  });
});

describe('the replies to an NC', () => {
  it('stay while the NC is open, and are sent; the old document does not hold them back', async () => {
    const p = await phone({ status: '0', errorMessage: 'This file is damaged.' });
    await queueOutstanding(p.app);
    await p.app.queue.run({ userId: ZED_ID, force: true });
    await withNcReply(p);
    const run = await p.app.queue.run({ userId: ZED_ID, force: true });
    expect(run.sent.map(j => j.kind)).toEqual(['ncRequirement']);
    expect(p.server.last('SubmitNcRequirement')!.fields).toMatchObject({ requirementId: '9301', msmeRemarks: 'fixed' });
  });

  it('survive the clean-up of the submitted application, with their photo', async () => {
    const p = await phone();
    await withNcReply(p);
    await clearSubmitted(p.app);
    expect(await p.jobs()).toEqual(['ncRequirement']);
    expect(p.bronze.activeNcDetails).not.toBeNull();
    expect(await p.photosLeft([NC_PHOTO])).toBe(1);
    expect(await p.photosLeft()).toBe(0);
  });

  it.each(['closed on this phone', 'answered from another phone', 'answered, and the next NC raised'])('are removed once the NC is %s', async how => {
    const p = await phone();
    await withNcReply(p);
    if (how === 'closed on this phone') markNcAnswered(p.bronze);
    else serverSays(p, { status: 2, nc1Status: 2, nc2Status: how.endsWith('raised') ? 1 : 0 });
    await clearSubmitted(p.app);
    expect(await p.jobs()).toEqual([]);
    expect([p.bronze.activeNcDetails, p.bronze.ncOneDetails]).toEqual([null, null]);
    expect(await p.photosLeft([NC_PHOTO])).toBe(0);
  });
});
