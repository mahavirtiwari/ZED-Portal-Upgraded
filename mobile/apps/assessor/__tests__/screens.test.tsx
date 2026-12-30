import React from 'react';
import { ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { COMPLETED, IN_PROGRESS } from '../src/models';
import { capturedEvidence, checkpointProblem, conformanceOf } from '../src/checkpoints';
import { FakeServer, makeApp } from './helpers/harness';
import { allocationAnswer, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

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

async function appWith(answer = loginAnswer()) {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(answer, SA_ID, ZED_ID);
  return app;
}

describe('Assessment Detail (AssessmentOptionsActivity)', () => {
  it('shows the lead assessor\'s steps and needs today\'s punch-in for every step but Attendance', async () => {
    const app = await appWith();
    const r = render(app, 'AssessmentOptions');
    expect(byTestId(r, 'option-open-meeting')).toHaveLength(1);
    expect(byTestId(r, 'option-close-meeting')).toHaveLength(1);
    expect(byTestId(r, 'option-final-submission')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['Basic Info', 'Assessment Checklist', 'Yes / Partial / No conformance per requirement']));
    await act(async () => handler(r, 'option-site-tour').props.onPress());
    expect(texts(r)).toContain('Please log the attendance today to proceed');
  });

  it('before the allocation the progress and the assessment type show the case totals (07 design)', async () => {
    const app = await appWith(loginAnswer({ allottedParameters: null, inputParameters: [{ parameterId: '1', parameterCode: 'A1', parameterName: 'One', isExcemptedFromSa: false }], caseParameters: 14, caseRequirements: 56 }));
    const r = render(app, 'AssessmentOptions');
    expect(texts(r)).toEqual(expect.arrayContaining(['0 of 56 requirements · 14 parameters', 'ZED Silver · 14 parameters · 56 requirements']));
  });

  it('renders nothing once the assessment is removed from the phone (end of the assessment)', async () => {
    const app = await appWith();
    const r = render(app, 'AssessmentOptions');
    await act(async () => {
      await app.deleteAssessorData();
    });
    expect(byTestId(r, 'assessment-options')).toHaveLength(0);
  });

  it('an assessor has no meetings or basic information, and the final submission', async () => {
    const answer = loginAnswer({ userType: 2 });
    answer.allottedParameters![0]!.status = IN_PROGRESS;
    const app = await appWith(answer);
    const r = render(app, 'AssessmentOptions');
    expect(byTestId(r, 'option-open-meeting')).toHaveLength(0);
    expect(byTestId(r, 'option-basic-info')).toHaveLength(0);
    expect(byTestId(r, 'option-final-submission')).toHaveLength(1);
    expect(texts(r)).toContain('Yes / Partial / No conformance per requirement');
  });

  // 2026-12-03 (the user: "Site tour will only be taken by lead now").
  it('a co-assessor sees the Site Tour locked to the lead and is told so; it does not open', async () => {
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const app = await appWith(loginAnswer({ userType: 2 }));
    app.details!.attendanceData!.attendanceList.push(newAttendance(null, 'LOGIN'));
    app.details!.isOpenMeetingSubmitted = true;
    const r = render(app, 'AssessmentOptions');
    expect(texts(r)).toContain('Lead Assessor only');
    await act(async () => handler(r, 'option-site-tour').props.onPress());
    expect(toast).toHaveBeenLastCalledWith('The site tour is taken by the Lead Assessor only', expect.anything());
    expect(byTestId(r, 'site-tour')).toHaveLength(0);
    expect(byTestId(r, 'assessment-options')).toHaveLength(1);
    toast.mockRestore();
  });

  it('the lead still opens the Site Tour after the opening meeting', async () => {
    const app = await appWith();
    app.details!.attendanceData!.attendanceList.push(newAttendance(null, 'LOGIN'));
    app.details!.isOpenMeetingSubmitted = true;
    const r = render(app, 'AssessmentOptions');
    expect(texts(r)).not.toContain('Lead Assessor only');
    await act(async () => handler(r, 'option-site-tour').props.onPress());
    expect(byTestId(r, 'site-tour')).toHaveLength(1);
  });

  it.each([1, 2])('after the opening meeting the questions open without a selfie on site (user type %s; rule 68, the user: "No change is required")', async userType => {
    const app = await appWith(loginAnswer({ userType }));
    app.details!.attendanceData!.attendanceList.push(newAttendance(null, 'LOGIN'));
    app.details!.isOpenMeetingSubmitted = true;
    app.details!.isSelfieSubmitted = false;
    const r = render(app, 'AssessmentOptions');
    await act(async () => handler(r, 'option-start-assessment').props.onPress());
    expect(r.root.findAll(n => (n.type as { name?: string }).name === 'ParametersPagerScreen')).toHaveLength(1);
  });

  it('after a punch out the punch-in check comes first (the "already punched out" branch cannot be reached)', async () => {
    const app = await appWith();
    const list = app.details!.attendanceData!.attendanceList;
    list.push(newAttendance(null, 'LOGIN', new Date(Date.now() - 3600_000)), newAttendance(null, 'LOGOUT'));
    const r = render(app, 'AssessmentOptions');
    await act(async () => handler(r, 'option-start-assessment').props.onPress());
    expect(texts(r)).toContain('Please log the attendance today to proceed');
  });
});

describe('Final submission checklist (V4, 2026-11-17)', () => {
  it("asks every item of the Admin's checklist before Submit and keeps the ticks with the closing data", async () => {
    const answer = loginAnswer({ userType: 2 });
    answer.allottedParameters![0]!.status = IN_PROGRESS;
    const app = await appWith(answer);
    app.details!.submitChecklist = [
      { id: 'coi', text: 'I have no conflict of interest with the unit.' },
      { id: 'answers', text: 'Every requirement has been assessed.' },
    ];
    const request = { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 2 };
    const r = render(app, 'FinalComments', { closeMeetingData: request, finalSubmission: true });
    expect(byTestId(r, 'submit-checklist')).toHaveLength(1);
    expect(texts(r)).toContain('0 of 2');

    // Not all ticked: nothing is submitted or saved (the app says so in a toast).
    await act(async () => handler(r, 'final-submit').props.onPress());
    expect((request as { submitChecklist?: string[]; endComment?: string }).submitChecklist).toBeUndefined();
    expect((request as { endComment?: string }).endComment).toBeUndefined();

    await act(async () => handler(r, 'check-coi').props.onPress());
    await act(async () => handler(r, 'check-answers').props.onPress());
    expect(texts(r)).toContain('2 of 2');
    // 2026-12-30 (rule 54): the comments are mandatory; spaces are none.
    act(() => r.root.findAll(n => n.props.testID === 'final-comment' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('  '));
    await act(async () => handler(r, 'final-submit').props.onPress());
    expect((request as { endComment?: string }).endComment).toBeUndefined();
    act(() => r.root.findAll(n => n.props.testID === 'final-comment' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('All parameters done'));
    await act(async () => handler(r, 'final-submit').props.onPress());
    expect((request as { endComment?: string }).endComment).toBe('All parameters done');
    // Parameters still to sync: saved on the phone with the ticks, sent with SubmitEndAssessment later.
    expect((request as { submitChecklist?: string[] }).submitChecklist).toEqual(['coi', 'answers']);
  });

  it('asks nothing for an assessment downloaded before the checklist existed', async () => {
    const app = await appWith(loginAnswer({ userType: 2 }));
    const r = render(app, 'FinalComments', { closeMeetingData: { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 2 }, finalSubmission: true });
    expect(byTestId(r, 'submit-checklist')).toHaveLength(0);
  });
});

describe('Assessment Detail (CompanyProfileActivity)', () => {
  it('shows the unit and its schedule; the allocation is done once the parameters are allotted', async () => {
    const app = await appWith();
    const r = render(app, 'CompanyProfile', { userType: 1, allottedParamsAvailable: true });
    expect(texts(r)).toEqual(expect.arrayContaining(['RN Test Enterprise Pvt Ltd', '24 Oct 2026', 'Parameter Allocation', 'Completed']));
    expect(texts(r)).toContain('0 of 3 requirements · 2 parameters');
  });

  it('shows the NIC sector with its name', async () => {
    const answer = loginAnswer();
    answer.companyProfile = { ...answer.companyProfile!, sectorId: '25', sectorName: 'Manufacture of fabricated metal products' };
    const app = await appWith(answer);
    const r = render(app, 'CompanyProfile', { userType: 1, allottedParamsAvailable: true });
    expect(texts(r)).toContain('25. Manufacture of fabricated metal products');
  });

  it('before the allocation the lead starts it', async () => {
    const app = await appWith(allocationAnswer());
    const r = render(app, 'CompanyProfile', { userType: 1, allottedParamsAvailable: false });
    expect(texts(r)).toContain('Locked · allocate parameters first');
    await act(async () => handler(r, 'start-alloc-button').props.onPress());
    expect(byTestId(r, 'allocation')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['ALLOCATION DETAILS', 'PARAMETERS', 'Exempted', 'Save allocation']));
  });
});

describe('QuestionsFragment', () => {
  it('validates the conformance, then "No" needs a comment, and saving completes the parameter', async () => {
    const app = await appWith();
    const results: string[] = [];
    const r = render(app, 'QuestionsPager', { parameterId: '9102', parameterName: 'Test Parameter Two', onResult: () => results.push('ok') });
    expect(texts(r)).toEqual(expect.arrayContaining(['Test Parameter Two', '1 of 1 requirement(s)', 'The unit trains its test staff', 'No option selected', 'Save']));
    await act(async () => handler(r, 'q-save').props.onPress());
    expect(texts(r)).toContain('Please enter required details');
    await act(async () => handler(r, 'q-no').props.onPress());
    await act(async () => handler(r, 'q-save').props.onPress());
    expect(texts(r)).toContain("Comments are mandatory when conformance is 'No'");
    // Comments are bullets: each observation is added as a point.
    act(() => handler(r, 'q-comment', 'onChangeText').props.onChangeText('  Not in place  '));
    act(() => handler(r, 'q-comment-add').props.onPress());
    act(() => handler(r, 'q-comment', 'onChangeText').props.onChangeText('No trainer named'));
    act(() => handler(r, 'q-comment-add').props.onPress());
    await act(async () => handler(r, 'q-save').props.onPress());
    const p = app.details!.allottedParameters!.find(x => x.parameterId === '9102')!;
    expect(p.status).toBe(COMPLETED);
    expect(p.requirements![0]).toMatchObject({ conformance: 'No', comments: '• Not in place\n• No trainer named', reviewNeeded: false });
    expect(results).toEqual(['ok']);
  });

  it('"Yes" needs at least one evidence; Review keeps the parameter in progress', async () => {
    const app = await appWith();
    const r = render(app, 'QuestionsPager', { parameterId: '9102', parameterName: 'Test Parameter Two' });
    await act(async () => handler(r, 'q-yes').props.onPress());
    await act(async () => handler(r, 'q-save').props.onPress());
    expect(texts(r)).toContain('Please add at least one Evidence');
    await act(async () => handler(r, 'q-review').props.onPress());
    const p = app.details!.allottedParameters!.find(x => x.parameterId === '9102')!;
    expect(p.status).toBe(IN_PROGRESS);
    expect(p.requirements![0]!.reviewNeeded).toBe(true);
  });

  // 2026-12-30 (rule 59): a requirement without checkpoints; an application paid before the rule has no remarkForYes.
  it.each([[true], [undefined]])('"Yes" of a new application needs a remark too (remarkForYes: %s)', async remarkForYes => {
    const answer = loginAnswer();
    const q = answer.allottedParameters![1]!.requirements![0]!;
    q.remarkForYes = remarkForYes;
    q.addedEvidences = [{ photoId: 'e1', name: 'Register', photo: 'AAAA' } as never];
    const app = await appWith(answer);
    const saved = () => app.details!.allottedParameters!.find(x => x.parameterId === '9102')!;
    const r = render(app, 'QuestionsPager', { parameterId: '9102', parameterName: 'Test Parameter Two' });
    await act(async () => {});
    await act(async () => handler(r, 'q-yes').props.onPress());
    await act(async () => handler(r, 'q-save').props.onPress());
    if (remarkForYes) {
      expect(texts(r)).toContain('Please add at least one remark for Yes');
      expect(saved().status).not.toBe(COMPLETED);
      act(() => handler(r, 'q-comment', 'onChangeText').props.onChangeText('Register seen'));
      act(() => handler(r, 'q-comment-add').props.onPress());
      await act(async () => handler(r, 'q-save').props.onPress());
    }
    expect(saved().status).toBe(COMPLETED);
  });
});

describe('evidences listed by the Admin (redesign)', () => {
  async function listedApp() {
    const answer = loginAnswer();
    answer.allottedParameters![1]!.requirements![0]!.listedEvidences = [
      { id: 71, name: 'Training register', mandatory: true, uploaded: true, verified: 'Yes' },
      { id: 72, name: 'Trainer certificate', mandatory: false, uploaded: false },
    ];
    return appWith(answer);
  }

  it('lists them instead of the free photos; each is answered, a Yes needs its photo, a No keeps the conformance from Yes', async () => {
    const app = await listedApp();
    const r = render(app, 'QuestionsPager', { parameterId: '9102', parameterName: 'Test Parameter Two' });
    expect(texts(r)).toEqual(expect.arrayContaining(['Required evidence · 0 of 2 done'.toUpperCase(), 'Training register', 'Trainer certificate', 'Mandatory']));
    expect(byTestId(r, 'q-capture-new')).toHaveLength(0);

    await act(async () => handler(r, 'q-yes').props.onPress());
    await act(async () => handler(r, 'q-save').props.onPress());
    expect(texts(r)).toContain('Please answer whether "Training register" is available at the site.');

    await act(async () => handler(r, 'ev-71-no').props.onPress());
    await act(async () => handler(r, 'ev-72-no').props.onPress());
    expect(texts(r)).toContain("Not available: the conformance can't be Yes.");
    await act(async () => handler(r, 'q-save').props.onPress());
    expect(texts(r)).toContain('The conformance cannot be Yes: "Training register" is not available at the site.');

    // No: the requirement is an NC (with its comment), and the answers travel with it.
    await act(async () => handler(r, 'q-no').props.onPress());
    act(() => handler(r, 'q-comment', 'onChangeText').props.onChangeText('Register not kept'));
    act(() => handler(r, 'q-comment-add').props.onPress());
    await act(async () => handler(r, 'q-save').props.onPress());
    const req = app.details!.allottedParameters!.find(x => x.parameterId === '9102')!.requirements![0]!;
    expect(req.conformance).toBe('No');
    expect(req.evidenceChecks).toEqual([
      { id: 71, available: 'No', photoIds: [] },
      { id: 72, available: 'No', photoIds: [] },
    ]);
  });
});

describe('checkpoints (V4: Yes / Partial / No per checkpoint)', () => {
  /** Requirement 9203 with two checkpoints: 9303 with a mandatory evidence, 9304 with actions needed. */
  function withCheckpoints(verified: string | null = 'Yes') {
    const answer = loginAnswer();
    const p = answer.allottedParameters!.find(x => x.parameterId === '9102')!;
    p.requirements![0]!.options = [
      { id: 9303, code: '1', label: 'The unit trains its test staff', checkpoint: { actions: [], evidences: [{ name: 'Training register', mandatory: true, uploaded: true, verified }], desktopAnswer: 'Yes' } },
      { id: 9304, code: '2', label: 'Training is recorded', checkpoint: { actions: ['Keep a training register', 'Train new staff'], evidences: [], desktopAnswer: 'Partial' } },
    ];
    return answer;
  }

  it('the requirement pager passes over a requirement with checkpoints: it is answered on the checkpoint screen (2026-12-14)', async () => {
    // Before, Next / Previous here showed it with every evidence of the requirement together and the desktop assessor's
    // answer ("DA: Partial"), which the product owner does not want on the site.
    const answer = withCheckpoints();
    const p = answer.allottedParameters!.find(x => x.parameterId === '9102')!;
    p.requirements!.push({ id: 9204 as never, options: [{ id: 9305, code: '1', label: 'A plain requirement' }], reviewNeeded: false } as never);
    const app = await appWith(answer);
    const r = render(app, 'QuestionsPager', { parameterId: '9102', parameterName: 'Test Parameter Two', start: 0 });
    expect(byTestId(r, 'cp-9303-yes')).toHaveLength(0);
    expect(texts(r).some(x => x.startsWith('DA:'))).toBe(false);
    expect(byTestId(r, 'q-save')).not.toHaveLength(0);
    expect(app.details!.allottedParameters!.find(x => x.parameterId === '9102')!.requirements).toHaveLength(2);
  });

  it('follows the web rules: a Yes needs the mandatory evidence not refused', () => {
    const q = withCheckpoints('No').allottedParameters!.find(x => x.parameterId === '9102')!.requirements![0]!;
    const yes = [{ id: 9303, answer: 'Yes', actions: [] }, { id: 9304, answer: 'Yes', actions: [] }];
    expect(checkpointProblem(q, yes)).toBe('Checkpoint 1: Yes needs every mandatory evidence; "Training register" was not verified.');
    expect(conformanceOf(yes)).toBe('Yes');
    expect(conformanceOf([{ id: 9303, answer: null, actions: [] }])).toBeNull();
  });

  it('counts a mandatory evidence the assessor photographed here for Yes (2026-12-15)', () => {
    const q = withCheckpoints('No').allottedParameters!.find(x => x.parameterId === '9102')!.requirements![0]!;
    const yes = [{ id: 9303, answer: 'Yes', actions: [] }, { id: 9304, answer: 'Yes', actions: [] }];
    const listed = [{ id: 71, name: 'Training register' }];
    expect(checkpointProblem(q, yes, undefined, capturedEvidence([{ id: 71, available: 'Yes', photoIds: [] }], listed))).not.toBeNull();
    expect(checkpointProblem(q, yes, undefined, capturedEvidence([{ id: 71, available: 'No', photoIds: ['p1'] }], listed))).not.toBeNull();
    // Matched by name (a checkpoint without evidence ids), or by id.
    expect(checkpointProblem(q, yes, undefined, capturedEvidence([{ id: 71, available: 'Yes', photoIds: ['p1'] }], listed))).toBeNull();
    const withIds = { ...q, options: q.options!.map(o => (o.checkpoint ? { ...o, checkpoint: { ...o.checkpoint, evidences: o.checkpoint.evidences.map(e => ({ ...e, id: 71 })) } } : o)) };
    expect(checkpointProblem(withIds, yes, undefined, capturedEvidence([{ id: 71, available: 'Yes', photoIds: ['p1'] }]))).toBeNull();
    expect(checkpointProblem(withIds, yes, undefined, capturedEvidence([{ id: 72, available: 'Yes', photoIds: ['p1'] }]))).not.toBeNull();
  });
});

describe('Parameter Allocation: assessor sheet (2026-12-02)', () => {
  it('opens a sheet of the team with roles, ticks the chosen one and clears it', async () => {
    const app = await appWith(allocationAnswer());
    const r = render(app, 'Allocation');
    await act(async () => handler(r, 'param-0-assignee').props.onPress());
    expect(byTestId(r, 'assessor-sheet')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Select assessor', 'Test Parameter One', 'RN Lead Assessor', 'Lead Assessor', 'RN Co Assessor', 'Co Assessor']));
    expect(texts(r)).not.toContain('Select');
    expect(byTestId(r, 'assessor-clear')).toHaveLength(0);
    await act(async () => handler(r, 'assessor-option-1').props.onPress());
    expect(byTestId(r, 'assessor-sheet')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['RN Co Assessor', 'Co Assessor']));
    // Reopened: the chosen one is selected and Clear selection takes it off.
    await act(async () => handler(r, 'param-0-assignee').props.onPress());
    expect(r.root.findAll(n => n.props.testID === 'assessor-option-1' && n.props.accessibilityState?.selected === true).length).toBeGreaterThan(0);
    await act(async () => handler(r, 'assessor-clear').props.onPress());
    expect(byTestId(r, 'assessor-sheet')).toHaveLength(0);
    expect(texts(r).filter(t => t === 'Select assessor').length).toBeGreaterThanOrEqual(2);
    act(() => r.unmount());
  });
});
