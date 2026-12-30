import React from 'react';
import { Alert, ToastAndroid, type AlertButton } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { COMPLETED, Status } from '../src/models';
import { FakeServer, makeApp } from './helpers/harness';
import { allocationAnswer, CO_ID, loginAnswer, SA_ID, tuAnswer, ZED_ID } from './helpers/fixtures';
import { PREFS } from '../src/db/stores';
import { syncedAt } from '../src/screens/SubmitParametersScreen';

jest.setTimeout(60000);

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
const optionIds = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root.findAll(n => typeof n.props.testID === 'string' && /^option-[a-z-]+$/.test(n.props.testID) && typeof n.props.onPress === 'function').map(n => n.props.testID as string).filter((v, i, a) => a.indexOf(v) === i);

async function appWith(answer = loginAnswer(), punchedIn = true) {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(answer, SA_ID, ZED_ID);
  if (punchedIn) app.details!.attendanceData!.attendanceList.push(newAttendance(null, null, 'LOGIN'));
  return app;
}

describe('Milestone home (AssessmentOptionsActivity + CompanyProfileActivity)', () => {
  it('first milestone, lead consultant: the sections in order with their statuses', async () => {
    const app = await appWith();
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(optionIds(r)).toEqual([
      'option-attendance',
      'option-site-photos',
      'option-open-meeting',
      'option-site-tour',
      'option-training-on-zed',
      'option-basic-info',
      'option-diagnostic-study',
      'option-handholding-action-plan',
      'option-technology-intervention',
      'option-training-on-handholding',
      'option-closing-meeting',
      'option-sync-data',
    ]);
    expect(texts(r)).toEqual(expect.arrayContaining(['In progress', 'Pending', 'Handholding Action Plan', 'Optional here · mandatory on the web portal', '0 of 11 sections completed']));
    // The opening meeting is needed first for the sections.
    await act(async () => handler(r, 'option-diagnostic-study').props.onPress());
    expect(texts(r)).toContain('Opening meeting is pending');
    // Without the site photos (toast) and before the sections are done (alert) nothing opens.
    await act(async () => handler(r, 'option-open-meeting').props.onPress());
    await act(async () => handler(r, 'option-closing-meeting').props.onPress());
    expect(byTestId(r, 'meeting')).toHaveLength(0);
    await act(async () => handler(r, 'option-site-photos').props.onPress());
    expect(byTestId(r, 'site-images')).toHaveLength(1);
  });

  it('without today\'s punch-in the milestone page stays (2026-12-04, as ZED SA): the sections ask for it, Attendance opens on tap', async () => {
    const app = await appWith(loginAnswer({ isOpenMeetingSubmitted: true }), false);
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(byTestId(r, 'attendance')).toHaveLength(0);
    expect(optionIds(r)).toContain('option-diagnostic-study');
    expect(texts(r)).toContain('Locked · punch in first');
    await act(async () => handler(r, 'option-diagnostic-study').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'attendance')).toHaveLength(0);
    expect(texts(r)).toContain('Please log the attendance today to proceed');
    await act(async () => handler(r, 'option-attendance').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'attendance')).toHaveLength(1);
  });

  it('after a punch out the sections lock again until the next punch in (2026-12-04)', async () => {
    const app = await appWith(loginAnswer({ isOpenMeetingSubmitted: true }));
    app.details!.attendanceData!.attendanceList.push(newAttendance(null, null, 'LOGOUT'));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(texts(r)).toContain('Locked · punched out, punch in again');
    await act(async () => handler(r, 'option-site-photos').props.onPress());
    expect(byTestId(r, 'site-images')).toHaveLength(0);
  });

  it('a co-consultant has no meetings, basic information or training on ZED, and the final submission', async () => {
    const app = await appWith(loginAnswer({ userType: 2, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    const ids = optionIds(r);
    expect(ids).toContain('option-final-submission');
    for (const id of ['option-site-photos', 'option-open-meeting', 'option-basic-info', 'option-training-on-zed', 'option-training-on-handholding', 'option-closing-meeting']) expect(ids).not.toContain(id);
  });

  it('second and third milestones show the progress review instead of the first milestone\'s sections', async () => {
    const app = await appWith(loginAnswer({ milestone: 3, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    const ids = optionIds(r);
    expect(ids).toContain('option-progress-review');
    expect(texts(r)).toContain('Progress Review 2');
    for (const id of ['option-diagnostic-study', 'option-handholding-action-plan', 'option-technology-intervention']) expect(ids).not.toContain(id);
    // 2026-12-01: milestone 3 has the site tour again (milestone 2 has none).
    expect(ids).toContain('option-site-tour');
  });

  // 2026-12-01: the user's milestone 2 lists: Parameter Allocation and Sync Data are sections there, no Basic Information.
  it('milestone 2, lead consultant: Parameter Allocation first, Sync Data last, no Basic Information', async () => {
    const app = await appWith(loginAnswer({ milestone: 2, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(optionIds(r)).toEqual([
      'option-parameter-allocation',
      'option-attendance',
      'option-site-photos',
      'option-open-meeting',
      'option-training-on-handholding',
      'option-progress-review',
      'option-closing-meeting',
      'option-sync-data',
    ]);
    // The separate allocation row of the other milestones is not there; the section says it is done.
    expect(byTestId(r, 'start-alloc-button')).toHaveLength(0);
    // Today's punch-in is not sent yet: Sync Data is pending (allocation and the two opening steps completed).
    expect(texts(r)).toContain('3 of 8 sections completed');
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    await act(async () => handler(r, 'option-parameter-allocation').props.onPress());
    expect(toast).toHaveBeenCalledWith('Parameters are allocated. Continue with the sections below.', expect.anything());
    toast.mockRestore();
    await act(async () => handler(r, 'option-sync-data').props.onPress());
    expect(byTestId(r, 'submit-parameters')).toHaveLength(1);
  });

  it('milestone 2: Sync Data is completed once nothing is left unsynced', async () => {
    const app = await appWith(loginAnswer({ milestone: 2, isOpenMeetingSubmitted: true }));
    app.details!.attendanceData!.attendanceList[0]!.isSubmitted = true;
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(texts(r)).toContain('4 of 8 sections completed');
  });

  // 2026-12-17: the Training on Handholding Implementation Plan is the lead's only.
  it('milestone 2, co-consultant: Attendance, Progress Review 1, Sync Data, Final Submission (no training)', async () => {
    const app = await appWith(loginAnswer({ milestone: 2, userType: 2, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(optionIds(r)).toEqual([
      'option-attendance',
      'option-progress-review',
      'option-sync-data',
      'option-final-submission',
    ]);
    expect(byTestId(r, 'start-alloc-button')).toHaveLength(0);
    expect(texts(r)).toContain('0 of 4 sections completed');
  });

  it('milestone 3, lead consultant: the user\'s list with the Owner Video Byte, no training', async () => {
    const app = await appWith(loginAnswer({ milestone: 3, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(optionIds(r)).toEqual([
      'option-parameter-allocation',
      'option-attendance',
      'option-site-photos',
      'option-open-meeting',
      'option-site-tour',
      'option-basic-info',
      'option-progress-review',
      'option-owner-video',
      'option-closing-meeting',
      'option-sync-data',
    ]);
    expect(byTestId(r, 'start-alloc-button')).toHaveLength(0);
    await act(async () => handler(r, 'option-owner-video').props.onPress());
    expect(byTestId(r, 'owner-video')).toHaveLength(1);
  });

  it('milestone 3, co-consultant: Attendance, Progress Review 2, Sync Data, Final Submission', async () => {
    const app = await appWith(loginAnswer({ milestone: 3, userType: 2, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(optionIds(r)).toEqual(['option-attendance', 'option-progress-review', 'option-sync-data', 'option-final-submission']);
  });

  it('milestone 1, co-consultant: no site tour (2026-12-01)', async () => {
    const app = await appWith(loginAnswer({ userType: 2, isOpenMeetingSubmitted: true }));
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(optionIds(r)).toEqual([
      'option-attendance',
      'option-diagnostic-study',
      'option-handholding-action-plan',
      'option-technology-intervention',
      'option-final-submission',
      'option-sync-data',
    ]);
  });

  it('technology upgradation: no attendance needed, its own section, no basic information or closing meeting', async () => {
    const app = await appWith(tuAnswer(), false);
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(byTestId(r, 'attendance')).toHaveLength(0);
    const ids = optionIds(r);
    expect(ids).toContain('option-technology-upgradation');
    for (const id of ['option-basic-info', 'option-closing-meeting', 'option-training-on-handholding', 'option-progress-review']) expect(ids).not.toContain(id);
  });

  it('renders nothing once the consultancy is removed from the phone', async () => {
    const app = await appWith();
    const r = render(app, 'AssessmentOptions');
    await act(async () => {
      await app.deleteAssessorData();
    });
    expect(byTestId(r, 'assessment-options')).toHaveLength(0);
  });
});

describe('Milestone home: the unit (CompanyProfileActivity)', () => {
  it('Scheduled shows the allotted date range (no BDS / HAP rows), the address with a red pin, and the allocation done', async () => {
    const app = await appWith();
    const r = render(app, 'CompanyProfile', { userType: 1, allottedParamsAvailable: true });
    expect(texts(r)).toEqual(expect.arrayContaining(['Scheduled', '24 – 31 Oct 2026', 'Plot 2, Test Road', 'Milestone 1', 'Parameter Allocation', 'Completed']));
    // 2026-12-04 (the user): the BDS and HAP rows are gone.
    expect(texts(r)).not.toContain('BDS (From & To)');
    expect(texts(r)).not.toContain('HAP (From & To)');
    expect(byTestId(r, 'profile-bds-date')).toHaveLength(0);
    expect(byTestId(r, 'profile-unit-address')).toHaveLength(1);
    const pin = r.root.findAll(n => n.props.testID === 'profile-unit-address')[0]!.findAll(n => n.props.color === '#C42B2B');
    expect(pin.length).toBeGreaterThan(0);
  });

  it('a lead consultant without allocated parameters is sent to the allocation by every section', async () => {
    const app = await appWith(allocationAnswer());
    const r = render(app, 'CompanyProfile', { userType: 1, allottedParamsAvailable: false });
    await act(async () => undefined);
    expect(texts(r)).toContain('Locked · finish Parameter Allocation');
    await act(async () => handler(r, 'option-site-photos').props.onPress());
    expect(byTestId(r, 'allocation')).toHaveLength(1);
  });

  it('the HAP dates belong to the first milestone only', async () => {
    const app = await appWith(loginAnswer({ milestone: 2 }));
    const r = render(app, 'CompanyProfile', { userType: 1, allottedParamsAvailable: true });
    expect(texts(r)).not.toContain('HAP (From & To)');
  });
});

describe('Baseline diagnostic study (2026-12-04: the checklist; a requirement without checkpoints keeps its page)', () => {
  it('copies the parameters, validates a requirement and completes the parameter', async () => {
    const app = await appWith(loginAnswer({ isOpenMeetingSubmitted: true }));
    const r = render(app, 'Module', { module: 'baselineDiagnostic' });
    expect(app.details!.baselineDiagnosticStudyData?.parameters).toHaveLength(2);
    // 2026-12-03 (migration 0126): numbered by the parameter's "Shown as", else its code, like the assessor app.
    expect(texts(r)).toEqual(expect.arrayContaining(['Test Parameter One', 'Test Parameter Two', '1', '2', 'Pending', '0 of 3 requirements']));
    await act(async () => handler(r, 'module-param-1-header').props.onPress());
    await act(async () => handler(r, 'module-param-1-req-0').props.onPress());
    expect(texts(r)).toEqual(expect.arrayContaining(['Requirement R3', 'The unit trains its test staff']));
    await act(async () => handler(r, 'req-proceed').props.onPress());
    expect(texts(r)).toContain('Missing/Invalid Data');
    // Conformance "No" needs the gaps identified.
    await act(async () => handler(r, 'req-conformance-no').props.onPress());
    await act(async () => handler(r, 'req-proceed').props.onPress());
    const param = app.details!.baselineDiagnosticStudyData!.parameters[1]!;
    expect(param.status).not.toBe(COMPLETED);
    act(() => void handler(r, 'req-gaps-add').props.onPress());
    act(() => handler(r, 'comment-input', 'onChangeText').props.onChangeText('No training plan'));
    await act(async () => handler(r, 'comment-add').props.onPress());
    await act(async () => handler(r, 'req-proceed').props.onPress());
    expect(param.status).toBe(COMPLETED);
    expect(param.requirements![0]).toMatchObject({ conformance: 'No', gapsIdentified: ['No training plan'], reviewNeeded: false });
    // The allotted parameters themselves are untouched.
    expect(app.details!.allottedParameters![1]!.status).toBe(0);
    // Back on the checklist: the requirement's gap is counted.
    expect(texts(r)).toEqual(expect.arrayContaining(['1 of 3 requirements', '1 gap(s)']));
  });

  // 2026-12-30 (rules 59 and 63): a picture is needed for Yes only; a handholding begun earlier asks one for Partial too.
  it.each([[undefined, false], [false, true]])('a Partial without a photo (mark %s) is accepted: %s', async (mark, accepted) => {
    const app = await appWith(loginAnswer({ isOpenMeetingSubmitted: true }));
    app.details!.allottedParameters![1]!.requirements![0]!.evidenceOptional = mark;
    const r = render(app, 'Module', { module: 'baselineDiagnostic' });
    await act(async () => handler(r, 'module-param-1-header').props.onPress());
    await act(async () => handler(r, 'module-param-1-req-0').props.onPress());
    expect(texts(r)).toContain(accepted ? 'At least 1 photograph is needed for “Yes”; maximum 5 allowed.' : 'At least 1 photograph is needed for “Yes” and “Partial”; maximum 5 allowed.');
    await act(async () => handler(r, 'req-conformance-partial').props.onPress());
    act(() => void handler(r, 'req-gaps-add').props.onPress());
    act(() => handler(r, 'comment-input', 'onChangeText').props.onChangeText('Training not recorded'));
    await act(async () => handler(r, 'comment-add').props.onPress());
    await act(async () => handler(r, 'req-proceed').props.onPress());
    expect(app.details!.baselineDiagnosticStudyData!.parameters[1]!.status === COMPLETED).toBe(accepted);
    expect(texts(r).includes('Missing/Invalid Data')).toBe(!accepted);
  });
});

describe('Basic information (nine groups)', () => {
  it('a group is completed when its fields are filled; Proceed waits for all groups', async () => {
    const app = await appWith(loginAnswer({ isOpenMeetingSubmitted: true }));
    const r = render(app, 'BasicInformation');
    expect(texts(r)).toEqual(expect.arrayContaining(['Occupational (Workplace) Safety', 'Financial Performance (Previous Financial Year)']));
    expect(byTestId(r, 'basic-footer-proceed')[0]?.props.accessibilityState).toMatchObject({ disabled: true });
    await act(async () => handler(r, 'basic-section-financialPerformance').props.onPress());
    // 2026-12-04 (audit L7): opening a section keeps its status; a change marks it in progress.
    expect(app.details!.saBasicInformation!.financialPerformance.status.status).toBe(Status.TO_START);
    await act(async () => handler(r, 'section-footer-proceed').props.onPress());
    expect(texts(r)).toContain('Required');
    act(() => handler(r, 'field-financialPerformance.turnover', 'onChangeText').props.onChangeText('120'));
    expect(app.details!.saBasicInformation!.financialPerformance.status.status).toBe(Status.IN_PROGRESS);
    act(() => handler(r, 'field-financialPerformance.grossProfit', 'onChangeText').props.onChangeText('12'));
    await act(async () => handler(r, 'section-footer-proceed').props.onPress());
    expect(app.details!.saBasicInformation!.financialPerformance).toMatchObject({ turnover: '120', grossProfit: '12', status: { status: Status.COMPLETED } });
    expect(texts(r)).toContain('Completed');
  });
});

// 2026-12-01: the approved designs "02 Parameter Allocation" (02 / 02b picker / 02c allocated / the empty states).
describe('Parameter Allocation (the approved designs)', () => {
  afterEach(() => jest.restoreAllMocks());
  const disabled = (r: ReactTestRenderer.ReactTestRenderer, id: string) => handler(r, id) == null || byTestId(r, id)[0]!.props.accessibilityState?.disabled === true;
  async function pick(r: ReactTestRenderer.ReactTestRenderer, index: number, who: string) {
    await act(async () => handler(r, `param-${index}-assignee`).props.onPress());
    expect(byTestId(r, 'assignee-picker')).toHaveLength(1);
    await act(async () => handler(r, `pick-${who}`).props.onPress());
    await act(async () => handler(r, 'picker-assign').props.onPress());
  }

  it('shows (2026-12-04: no two-day rule) the team with their IDs and one split row per parameter; Save waits for an allotment', async () => {
    const app = await appWith(allocationAnswer());
    const r = render(app, 'Allocation');
    await act(async () => undefined);
    expect(texts(r)).toEqual(
      expect.arrayContaining([
        'TEAM',
        'RN Lead Consultant',
        `${SA_ID} · you`,
        `${CO_ID} · Co-consultant`,
        'PARAMETER SPLIT',
        '0 of 2 allotted',
        'Test Parameter One',
        'Parameter 1',
        'Assign',
      ]),
    );
    expect(texts(r)).not.toContain('ALLOCATION PREVIEW');
    expect(disabled(r, 'submit-allocation')).toBe(true);
    expect(disabled(r, 'reset-allocation')).toBe(true);
  });

  it('the picker allots a parameter (Lead / Co pill), Save names the missing one, Reset clears, Submit sends every assignee', async () => {
    const server = new FakeServer();
    const { app } = await makeApp(server);
    await app.saveDetails(allocationAnswer(), SA_ID, ZED_ID);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = render(app, 'Allocation');
    await act(async () => undefined);

    await pick(r, 0, SA_ID);
    expect(byTestId(r, 'assignee-picker')).toHaveLength(0);
    expect(byTestId(r, 'param-0-pill')[0]!.findByType('Text' as never).props.children).toBe('Lead');
    expect(texts(r)).toEqual(expect.arrayContaining(['1 of 2 allotted', 'ALLOCATION PREVIEW', 'Lead Consultant · Parameter 1', '1 parameter', '1 of 2 parameters']));

    // Save with the second one open: the old check, the row marked.
    await act(async () => handler(r, 'submit-allocation').props.onPress());
    expect(alert).toHaveBeenLastCalledWith('', 'Please assign all the parameters to proceed', expect.anything(), expect.anything());
    expect(texts(r)).toContain('Assign this parameter');

    await act(async () => handler(r, 'reset-allocation').props.onPress());
    expect(texts(r)).toContain('0 of 2 allotted');

    await pick(r, 0, SA_ID);
    await pick(r, 1, CO_ID);
    expect(byTestId(r, 'param-1-pill')[0]!.findByType('Text' as never).props.children).toBe('Co');
    expect(texts(r)).toEqual(expect.arrayContaining(['2 of 2 allotted', 'Co-consultant · Parameter 2', '2 of 2 parameters']));

    alert.mockImplementation((_t, _m, buttons?: AlertButton[]) => buttons?.find(b => b.text === 'Submit')?.onPress?.());
    await act(async () => handler(r, 'submit-allocation').props.onPress());
    await act(async () => undefined);
    expect(server.last('SubmitAllocation')!.json!.allocatedParameters).toEqual([
      expect.objectContaining({ parameterId: '9101', assigneeId: SA_ID, assigneeName: 'RN Lead Consultant' }),
      expect.objectContaining({ parameterId: '9102', assigneeId: CO_ID, assigneeName: 'RN Co Consultant' }),
    ]);
  });
});

// 2026-12-01: the approved designs "11 Sync Data" (M2) and "14 Sync Data" (M3).
describe('Sync Data (the approved designs)', () => {
  afterEach(() => jest.restoreAllMocks());

  it('"Nothing to sync" with the last sync of this phone, Sync Now off', async () => {
    const app = await appWith(loginAnswer({ userType: 2, milestone: 2 }));
    app.prefs.set(PREFS.syncData, `last_synced_${app.userId}`, new Date(2026, 1, 17, 9, 38).toISOString());
    const r = render(app, 'SubmitParameters');
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['No data available to sync at this time.', 'Nothing to sync', 'Last synced successfully', '17 Feb 2026, 9:38 AM', 'Check again']));
    expect(byTestId(r, 'sync-now')[0]!.props.accessibilityState?.disabled).toBe(true);
  });

  it('the queue with its counts, then Sync Now sends the opening meeting before the selfie and shows "All data synced"', async () => {
    const server = new FakeServer();
    const { app } = await makeApp(server);
    await app.saveDetails(loginAnswer({ milestone: 2, isOpenMeetingSubmitted: true }), SA_ID, ZED_ID);
    await app.store.saveMeeting(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, true);
    await app.store.saveSelfie(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', selfieImage: { photoId: 's1', photo: 'QUJD', name: 'selfie', type: 0 } });
    const r = render(app, 'SubmitParameters');
    await act(async () => undefined);
    expect(texts(r)).toEqual(
      expect.arrayContaining([
        'SYNC QUEUE',
        'Opening Meeting',
        'Selfie on Site',
        'Queued',
        'Total to upload',
        'Not synced from this phone yet',
        'Do not change the phone mid-milestone — unsynced data may be lost.',
      ]),
    );
    expect(texts(r).some(t => t.endsWith('waiting to upload'))).toBe(true);
    await act(async () => handler(r, 'sync-now').props.onPress());
    await act(async () => undefined);
    const urls = server.requests.map(q => q.url.split('/').pop());
    expect(urls.indexOf('SubmitStartAssessment')).toBeGreaterThanOrEqual(0);
    expect(urls.indexOf('SubmitStartAssessment')).toBeLessThan(urls.indexOf('SubmitSelfie'));
    expect(texts(r)).toEqual(expect.arrayContaining(['All data synced', 'SYNCED ITEMS', 'Synced', 'Total uploaded', 'Everything is up to date']));
    expect(app.prefs.get(PREFS.syncData, `last_synced_${app.userId}`)).toBeTruthy();
  });

  it('Sync Now goes past a refusal and lists what was not sent: the selfie waits for the opening meeting', async () => {
    const server = new FakeServer(req => (req.url.endsWith('SubmitStartAssessment') ? { status: '0', errorMessage: 'Refused' } : { status: '1' }));
    const { app } = await makeApp(server);
    await app.saveDetails(loginAnswer({ milestone: 2, isOpenMeetingSubmitted: true }), SA_ID, ZED_ID);
    await app.store.saveMeeting(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, true);
    await app.store.saveSelfie(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', selfieImage: { photoId: 's1', photo: 'QUJD', name: 'selfie', type: 0 } });
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = render(app, 'SubmitParameters');
    await act(async () => undefined);
    await act(async () => handler(r, 'sync-now').props.onPress());
    await act(async () => undefined);
    // 2026-12-04 (audit M7): one alert at the end with every item not sent and its reason.
    const [title, message] = alert.mock.calls.at(-1)!;
    expect(title).toBe('Some items were not sent');
    expect(message).toContain('Opening Meeting: Refused');
    expect(message).toContain('Selfie on Site: Please sync Opening Meeting data to sync Selfie');
    expect(server.last('SubmitSelfie')).toBeUndefined();
    expect(texts(r)).toContain('SYNC QUEUE');
  });

  it('says the last sync as the design does', () => {
    const now = new Date(2026, 11, 1, 18, 0);
    expect(syncedAt(new Date(2026, 11, 1, 18, 42), now)).toBe('today, 6:42 PM');
    expect(syncedAt(new Date(2026, 1, 17, 20, 10), now)).toBe('17 Feb 2026, 8:10 PM');
    expect(syncedAt(new Date(2026, 1, 17, 0, 5), now)).toBe('17 Feb 2026, 12:05 AM');
  });
});
