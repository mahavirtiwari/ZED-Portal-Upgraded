import { certificationDetailsOf, normalizeNcDetails, Status, type NcDetails } from '../src/models';
import { queueNcRequirement, queueOutstanding } from '../src/sync/queue';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { legacyPhoto, writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

/**
 * 2026-12-30 (the user confirmed rule 45): the server refuses a document left on this phone after the unit's Final Submit. It stays
 * on the phone and in Pending Uploads with the reason, and it does not hold back the replies to an NC.
 */
const REFUSED = 'Invalid Details.';

async function phoneWithLeftDocument() {
  const server = new FakeServer(req => (req.url.endsWith('SubmitEvidenceV2') ? { status: '0', errorMessage: REFUSED } : { status: '1' }));
  const dbs = { loginDb: await memoryDb(), mediaDb: await memoryDb() };
  await writeLegacyLoginRow(dbs.loginDb, 'PW');
  await writeLegacyPhotoRows(dbs.mediaDb);
  const { app } = await makeApp(server, dbs);
  await app.offlineLogin(ZED_ID, 'PW');
  const bronze = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
  bronze.status = 2;
  return { server, app, bronze, document: bronze.parameters![0]!.requirements![0]!.evidences![0]! };
}

describe('a document left on the phone after the Final Submit', () => {
  it('is kept with its photos and shown as not sent, with the reason', async () => {
    const { app, document } = await phoneWithLeftDocument();
    await queueOutstanding(app);
    await app.queue.run({ userId: ZED_ID, force: true });
    const jobs = await app.queue.list(ZED_ID);
    expect(jobs.map(j => [j.kind, j.status, j.lastError])).toEqual([['evidence', 'failed', REFUSED]]);
    expect(document.status).toBe(Status.COMPLETED);
    expect(document.photos).toHaveLength(2);
  });

  it('does not hold back the reply to an NC saved offline', async () => {
    const { server, app, bronze } = await phoneWithLeftDocument();
    await queueOutstanding(app);
    await app.queue.run({ userId: ZED_ID, force: true });

    bronze.nc1Status = 1;
    bronze.activeNcDetails = normalizeNcDetails({
      status: '1',
      products: [],
      parameters: [
        {
          id: '41',
          code: '1',
          label: 'Leadership',
          requirements: [{ id: '9301', code: '1', status: Status.COMPLETED, msmeRemarks: 'fixed', photos: [legacyPhoto('ZEDRNTEST00011700000000001', 'a1.jpg')] }],
        },
      ],
    } as unknown as NcDetails);
    await queueNcRequirement(app, 'Bronze', '9301', '1. Leadership');
    const run = await app.queue.run({ userId: ZED_ID, force: true });
    expect(run.sent.map(j => j.kind)).toEqual(['ncRequirement']);
    expect(server.last('SubmitNcRequirement')!.fields).toMatchObject({ requirementId: '9301', msmeRemarks: 'fixed' });
    // Also after the next sign-in, when the document is tried and refused again first.
    bronze.activeNcDetails.parameters![0]!.requirements![0]!.status = Status.COMPLETED;
    await queueOutstanding(app);
    expect((await app.queue.run({ userId: ZED_ID, force: true })).sent.map(j => j.kind)).toEqual(['ncRequirement']);
  });
});
