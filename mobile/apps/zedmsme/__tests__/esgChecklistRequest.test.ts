import { FakeServer, makeApp } from './helpers/harness';

/**
 * 2026-12-04 (the owner: ESG checklist "Certification level / Sector / NIC Sector wise"): the app names the unit and the level
 * it fills the checklist for, so the server leaves out the questions the Admin limited to other levels or sectors.
 */
describe('GetEsgChecklist', () => {
  it('asks for the checklist of the signed-in unit and the level', async () => {
    const server = new FakeServer(() => ({ version: '1.7.3', sections: [] }));
    const { app } = await makeApp(server);
    await app.api.getEsgChecklist('ZEDMSME000001', 'Gold');
    // Without them (as the older builds): the server sends every enabled question.
    await app.api.getEsgChecklist(null, 'Gold');
    expect(server.requests.map(r => r.url.replace(/^.*mobileapi\//i, ''))).toEqual([
      'msme/GetEsgChecklist?zedId=ZEDMSME000001&certificationType=Gold',
      'msme/GetEsgChecklist',
    ]);
  });
});
