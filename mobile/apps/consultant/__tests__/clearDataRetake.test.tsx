import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import type { T } from '../src/content/texts';
import { openAssessment, signIn } from '../src/flows/login';
import { siteTourSubmitted, submitSiteTour } from '../src/flows/submissions';
import { milestoneSections } from '../src/milestone';
import { EVIDENCE_SITE_TOUR, Status, type AllottedParameters, type AssessmentDetails, type ConsultantPhoto, type PhotoInformation } from '../src/models';
import type { AssessmentSummary } from '../src/portfolio';
import { encodeTourComment, sectionsOf, tourCounts, tourShortfall } from '../src/siteTour';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/**
 * 2026-12-01, the user on the ZED Consultant app: "when clearing the data. It is not being cleared and I am not able to take
 * new pictures. It is showing completed and inside screen is not opening. I have synced the data."
 */

const ID = SA_ID + ZED_ID;
const OWNER = ZED_ID + SA_ID;

const unit = (): AssessmentSummary => ({ zedId: ZED_ID, certificationType: 'Silver', enterpriseName: 'RN Unit', stage: 'inProgress', canOpen: true, userType: 1, milestone: 1 });

/** One section, filled to its maximum once the consultant's two photos are on the server. */
const sections = (uploaded: number, mine: number) => [{ id: 'gate', no: 1, title: 'Gate', hint: 'Name board', min: 1, max: 2, uploaded, mine }];

function server() {
  const s = { uploaded: 0, mine: 0, fake: null as unknown as FakeServer };
  s.fake = new FakeServer(r => {
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID }, assessments: [unit()] };
    if (name === 'Assessment')
      return { ...loginAnswer({ isOpenMeetingSubmitted: true, siteTourSections: sections(s.uploaded, s.mine) } as Partial<AssessmentDetails>), appToken: 'tok-u' };
    return { status: '1' };
  });
  return s;
}

const stored = (photoId: string): PhotoData => ({ photoId, photo: 'P'.repeat(400), photoPath: `/files/${photoId}.jpg`, associatedId: OWNER, status: 0, isPdf: false });

/** A tour photo taken on the phone (evidence row + photo table). */
async function takeTourPhoto(app: SaApp, photoId: string): Promise<PhotoInformation> {
  await app.photos.insert(stored(photoId));
  const info: PhotoInformation = { photoId, evidenceId: SA_ID + photoId, photo: 'B64', type: EVIDENCE_SITE_TOUR, comment: encodeTourComment(sectionsOf(app.details), 'gate', photoId) };
  await app.store.saveEvidence(app.userId, info);
  return info;
}

const siteTour = (app: SaApp) => milestoneSections(app.details!, false).find(s => s.id === 'site-tour')!;
const tourCalls = (s: ReturnType<typeof server>) => s.fake.requests.filter(q => q.url.endsWith('SubmitSiteTour'));
/** Room left in the Gate section for the phone's next photo (as the site tour screens count it). */
const room = async (app: SaApp) => {
  const d = app.details!;
  const list = sectionsOf(d);
  return list[0]!.max - tourCounts(list, await app.store.evidencesOfType(ID, EVIDENCE_SITE_TOUR), d.isSiteTourSubmitted).gate!;
};

/** Signed in, the case opened, the site tour taken (two photos) and synced; the server now has them as the consultant's. */
async function syncedTour() {
  const s = server();
  const { app } = await makeApp(s.fake);
  await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
  expect((await openAssessment(app, unit(), true)).kind).toBe('open');
  const photos = [await takeTourPhoto(app, 'old-1'), await takeTourPhoto(app, 'old-2')];
  expect(await submitSiteTour(app, photos)).toMatchObject({ status: '1' });
  await siteTourSubmitted(app, photos);
  s.uploaded = 2;
  s.mine = 2;
  // Opened again online: the server's counts come with the case.
  expect((await openAssessment(app, unit(), true)).kind).toBe('open');
  return { app, s };
}

describe('Clear data → take the site tour again', () => {
  it('a synced site tour is Completed and full: no new photo can be taken (the reported state)', async () => {
    const { app, s } = await syncedTour();
    expect(tourCalls(s).every(q => q.json!.replaceOwn === undefined)).toBe(true);
    expect(siteTour(app)).toMatchObject({ status: 'Completed', submitted: true });
    expect(await room(app)).toBe(0);
  });

  it('clearing it removes its photos and opens the site tour again, with room for new photos', async () => {
    const { app } = await syncedTour();
    const listed = (await app.dataSections(ZED_ID)).find(x => x.id === 'site-tour')!;
    expect(listed).toMatchObject({ unsent: false, note: 'Sent: the Site Tour opens again. The photos you take replace the ones you sent once synced.' });

    expect(await app.clearSections(ZED_ID, ['site-tour'])).toBe(true);
    expect(await app.store.evidencesOfType(ID, EVIDENCE_SITE_TOUR)).toEqual([]);
    expect(await app.photos.get('old-1')).toBeNull();
    expect((await app.dataSections(ZED_ID)).map(x => x.id)).not.toContain('site-tour');
    const row = (await app.store.load(ID))!;
    expect(row).toMatchObject({ isSiteTourSubmitted: false, siteTourRedo: true });
    expect(siteTour(app).submitted).toBeUndefined();
    expect(siteTour(app).status).toBeNull();
    // The consultant's own photos on the server are not counted: they are replaced by the new tour.
    expect(sectionsOf(app.details)[0]!.uploaded).toBe(0);
    expect(await room(app)).toBe(2);
  });

  it('reopened after a sync it stays open; the new tour replaces the earlier photos and then counts as the server has it', async () => {
    const { app, s } = await syncedTour();
    await app.clearSections(ZED_ID, ['site-tour']);
    app.closeAssessment();
    expect((await openAssessment(app, unit(), true)).kind).toBe('open');
    expect(app.details).toMatchObject({ isSiteTourSubmitted: false, siteTourRedo: true });
    expect(siteTour(app).submitted).toBeUndefined();
    expect(await room(app)).toBe(2);

    const fresh = await takeTourPhoto(app, 'new-1');
    expect(await room(app)).toBe(1);
    const before = tourCalls(s).length;
    expect(await submitSiteTour(app, [fresh])).toMatchObject({ status: '1' });
    const sent = tourCalls(s).slice(before);
    expect(sent).toHaveLength(1);
    expect(sent[0]!.json).toMatchObject({ replaceOwn: true, siteTour: [{ photoId: 'new-1', section: 'gate' }] });
    await siteTourSubmitted(app, [fresh]);
    expect(app.details!.isSiteTourSubmitted).toBe(true);
    expect(app.details!.siteTourRedo).toBeUndefined();
    expect(app.details!.siteTourSections![0]).toMatchObject({ uploaded: 1, mine: 1 });
    expect(siteTour(app)).toMatchObject({ status: 'Completed', submitted: true });
  });

  it('a closed milestone (closing meeting in) keeps its site tour done: only the photos on the phone go', async () => {
    const { app } = await syncedTour();
    app.details!.isCloseMeetingSubmitted = true;
    await app.update();
    expect((await app.dataSections(ZED_ID)).find(x => x.id === 'site-tour')!.note).toBe('Sent: only the photos kept on the phone are removed.');
    await app.clearSections(ZED_ID, ['site-tour']);
    expect(await app.store.evidencesOfType(ID, EVIDENCE_SITE_TOUR)).toEqual([]);
    expect(app.details).toMatchObject({ isSiteTourSubmitted: true });
    expect(app.details!.siteTourRedo).toBeUndefined();
  });

  it('"It is not being cleared": a sent section is not listed again once its photos are cleared', async () => {
    const { app } = await syncedTour();
    const d = app.details!;
    await app.photos.insert(stored('plan-1'));
    const params = JSON.parse(JSON.stringify(d.allottedParameters)) as AllottedParameters[];
    Object.assign(params[0]!.requirements![0]!, { conformance: 'Yes', capturedEvidences: [{ ...stored('plan-1'), photo: null } as ConsultantPhoto] });
    d.handholdingActionPlanData = { status: Status.SUBMITTED, parameters: params };
    d.zedTrainingInfo = { status: Status.SUBMITTED, trainingTopic: 'ZED' };
    await app.update();
    const ids = async () => (await app.dataSections(ZED_ID)).map(x => x.id);
    expect(await ids()).toContain('handholding-action-plan');
    // A sent training without photos on the phone has nothing left to clear.
    expect(await ids()).not.toContain('training-on-zed');
    await app.clearSections(ZED_ID, ['handholding-action-plan']);
    expect(await ids()).not.toContain('handholding-action-plan');
    // The answers stay as the server has them.
    expect((await app.store.load(ID))!.handholdingActionPlanData).toMatchObject({ status: Status.SUBMITTED });
  });
});

describe('Clear data sheet: the sent site tour', () => {
  it('says the site tour opens again, and clearing it from the case card does so', async () => {
    const { app } = await syncedTour();
    app.closeAssessment();
    let r!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      r = ReactTestRenderer.create(
        <UiHost>
          <SaAppProvider app={app}>
            <StackNavigator screens={SCREENS} initial={{ name: 'Home' }} />
          </SaAppProvider>
        </UiHost>,
      );
    });
    await act(async () => undefined);
    const press = async (id: string) => {
      const node = r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
      if (!node) throw new Error(`nothing to press: ${id}`);
      await act(async () => node.props.onPress());
      await act(async () => undefined);
    };
    await press('clean-' + ZED_ID);
    const texts = () => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => String(n.props.children ?? ''));
    expect(texts()).toContain('Sent: the Site Tour opens again. The photos you take replace the ones you sent once synced.');
    await press('clear-row-site-tour');
    await press('clear-selected');
    await press('clear-confirm');
    expect((await app.store.load(ID))!).toMatchObject({ isSiteTourSubmitted: false, siteTourRedo: true });
  });
});


/**
 * 2026-12-04, the user: "I have captured site tour photos and site photos also, but getting the error" (the closing meeting:
 * "Site Tour: \"Unit Entrance & Signage\" needs at least 1 photo (0 captured)"). A first tour synced without the case being
 * opened again kept the counts from before it was sent, and once submitted the phone's photos were no longer counted.
 */
describe('A first site tour synced: the closing meeting counts it', () => {
  const t: T = (key, f) => `${key}:${JSON.stringify(f ?? {})}`;
  it('the sections have the photos just sent, before and after the photos leave the phone', async () => {
    const s = server();
    const { app } = await makeApp(s.fake);
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    expect((await openAssessment(app, unit(), true)).kind).toBe('open');
    const list = () => sectionsOf(app.details);
    const photos = [await takeTourPhoto(app, 'p-1')];
    expect(tourShortfall(t, list(), tourCounts(list(), [], false))).toContain('siteTour.shortfall');
    expect(await submitSiteTour(app, photos)).toMatchObject({ status: '1' });
    await siteTourSubmitted(app, photos);
    expect(app.details!.isSiteTourSubmitted).toBe(true);
    // The phone still holds the photo: counted.
    expect(tourShortfall(t, list(), tourCounts(list(), await app.store.evidencesOfType(ID, EVIDENCE_SITE_TOUR), true))).toBeNull();
    // The photos cleared from the phone: the sections' counts as the server now has them.
    expect(list()[0]!.uploaded).toBe(1);
    expect(tourShortfall(t, list(), tourCounts(list(), [], true))).toBeNull();
  });
});
