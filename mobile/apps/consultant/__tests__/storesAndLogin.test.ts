import { AssessorStore, PREFS } from '../src/db/stores';
import { login, normalizeLoginInput, normalizeSignIn } from '../src/flows/login';
import {
  addEntry,
  attendanceDays,
  formatMinutes,
  gsonDate,
  isAttendanceDoneToday,
  isLoggedInToday,
  isLoggedOutToday,
  newAttendance,
  nextPunch,
  openPairToday,
  pairMinutes,
  parseGsonDate,
  timeOf,
  todayPairs,
} from '../src/attendance';
import { base64Decode } from '../src/util/base64';
import { FakeServer, makeApp } from './helpers/harness';
import { allocationAnswer, loginAnswer, SA_ID, tuAnswer, ZED_ID } from './helpers/fixtures';
import { memoryDb } from './helpers/sqljs';

const input = { assessorId: SA_ID, password: 'Secret1', zedId: ZED_ID };

describe('com.zed.assessmentdb (AssessorDataAccessObject with Gson DateFormat.FULL)', () => {
  it('reads rows written by the legacy app, with its full-style attendance dates', async () => {
    const db = await memoryDb();
    db.raw.run('create table if not exists AssessorData(UserId text, AssessorDataColumn text, OpenMeetingData text, SelfieData text, OpenCloseMeetingData text,  PRIMARY KEY (UserId));');
    db.raw.run('create table if not exists EvidenceData(UserId text, EvidenceId text, EvidenceDataColumn text, EvidenceTypeColumn integer,  PRIMARY KEY (EvidenceId));');
    const legacy = {
      ...loginAnswer({ isOpenMeetingSubmitted: true }),
      technologyUpgradationStatus: 'TO_START',
      zedTrainingInfo: { status: 'COMPLETED', trainingTopic: 'ZED basics' },
      attendanceData: { attendanceList: [{ time: 'Saturday, October 24, 2026 at 9:05:00 AM', attendanceType: 'LOGIN', isSubmitted: true, comments: 'Agenda' }] },
    };
    db.raw.run('INSERT INTO AssessorData VALUES (?, ?, ?, NULL, NULL)', [SA_ID + ZED_ID, JSON.stringify(legacy), JSON.stringify({ saId: SA_ID, zedId: ZED_ID, assessmentPhotos: [{ name: 'Site Exterior Photo', photo: 'B64' }] })]);
    const store = new AssessorStore(db);
    await store.ensureSchema();
    const d = await store.load(SA_ID + ZED_ID);
    expect(d?.zedTrainingInfo?.trainingTopic).toBe('ZED basics');
    const t = new Date(timeOf(d!.attendanceData!.attendanceList[0]!));
    expect([t.getFullYear(), t.getMonth(), t.getDate(), t.getHours(), t.getMinutes()]).toEqual([2026, 9, 24, 9, 5]);
    expect((await store.meeting(SA_ID + ZED_ID, true))?.assessmentPhotos?.[0]?.name).toBe('Site Exterior Photo');
  });

  it('writes and reads back the full date format; older variants and ISO dates still read', () => {
    const now = new Date(2026, 9, 24, 19, 17, 0);
    expect(gsonDate(now)).toBe('Saturday, October 24, 2026 at 7:17:00 PM');
    expect(parseGsonDate(gsonDate(now))).toBe(now.getTime());
    expect(parseGsonDate('October 24, 2026, 7:17:00 PM')).toBe(now.getTime());
    expect(parseGsonDate('Oct 24, 2026 12:05:09 AM')).toBe(new Date(2026, 9, 24, 0, 5, 9).getTime());
    expect(parseGsonDate('2026-10-24T19:17:00+05:30')).toBe(Date.parse('2026-10-24T19:17:00+05:30'));
    expect(parseGsonDate('')).toBe(0);
  });
});

describe('Login (LoginActivity)', () => {
  it('trims and upper-cases the IDs; a blank field stops', () => {
    expect(normalizeLoginInput(' zedcc1 ', ' pw ', 'zedmsme1')).toEqual({ assessorId: 'ZEDCC1', password: 'pw', zedId: 'ZEDMSME1' });
    expect(normalizeLoginInput('A', ' ', 'Z')).toBeNull();
  });

  it('reads look-alike digits of a phone keyboard as plain ones (2026-12-24); the password stays as typed', () => {
    expect(normalizeSignIn('zedcc\u00b2\u2075', 'pw\u00b2')).toEqual({ assessorId: 'ZEDCC25', password: 'pw\u00b2' });
    expect(normalizeLoginInput('ZEDCC\uff11', 'pw', 'zedmsme\u2075\u200b1')).toEqual({ assessorId: 'ZEDCC1', password: 'pw', zedId: 'ZEDMSME51' });
  });

  it('calls the consultancy host, stores the first answer and keeps the offline credential as a hash', async () => {
    const server = new FakeServer(() => loginAnswer());
    const { app, prefs } = await makeApp(server);
    const out = await login(app, input, true);
    expect(out).toMatchObject({ kind: 'proceed', userType: 1, allottedParamsAvailable: true, toast: 'Login Successful.' });
    expect(server.last('SA/Login')!.url).toBe('http://10.0.2.2:5105/consultancymobileapi/SA/Login');
    expect(server.last('SA/Login')!.json).toMatchObject({ assessorId: SA_ID, password: 'Secret1', zedId: ZED_ID, version: '1.3', deviceInfo: { deviceId: 'test-device-1' } });
    expect(app.details!.milestone).toBe(1);
    expect(prefs.get(PREFS.login, PREFS.loginPassword)).toMatch(/^zed1\$pbkdf2-sha256\$/);
    expect(base64Decode(prefs.get(PREFS.login, PREFS.loginAssessorId)!)).toBe(SA_ID);
    expect((await login(app, { ...input, password: 'secret1' }, false)).kind).toBe('toast');
    expect(await login(app, input, false)).toMatchObject({ kind: 'proceed', allottedParamsAvailable: true });
  });

  it('later sign-ins keep the work on the phone and take the server flags; another milestone waits for the unsent work (2026-12-26)', async () => {
    let answer = loginAnswer();
    const { app } = await makeApp(new FakeServer(() => answer));
    await login(app, input, true);
    app.details!.baselineDiagnosticStudyData = { status: 'IN_PROGRESS' as never, parameters: [] };
    await app.update();
    answer = loginAnswer({ isOpenMeetingSubmitted: true, isBasicInfoSubmitted: true });
    expect((await login(app, input, true)).kind).toBe('proceed');
    expect(app.details!.baselineDiagnosticStudyData?.status).toBe('IN_PROGRESS');
    expect(app.details!.isOpenMeetingSubmitted).toBe(true);
    expect(app.details!.isBasicInfoSubmitted).toBe(true);
    answer = loginAnswer({ milestone: 2 });
    app.details!.baselineDiagnosticStudyData = { status: 'IN_PROGRESS' as never, parameters: [{ ...app.details!.allottedParameters![0]!, status: 2 }] };
    await app.update();
    const out = await login(app, input, true);
    expect(out.kind).toBe('alert');
    expect((out as { message: string }).message).toContain('unsent work of Silver milestone 1');
  });

  it('a stored technology upgradation without parameters is kept; no offline credential then', async () => {
    let answer = tuAnswer();
    const { app, prefs } = await makeApp(new FakeServer(() => answer));
    expect(await login(app, input, true)).toMatchObject({ kind: 'proceed', allottedParamsAvailable: false });
    app.details!.technologyUpgradationStatus = 'SUBMITTED' as never;
    await app.update();
    answer = tuAnswer();
    await login(app, input, true);
    expect(app.details!.technologyUpgradationStatus).toBe('SUBMITTED');
    expect(prefs.get(PREFS.login, PREFS.loginPassword)).toBeFalsy();
  });

  it('before the allocation the answer is replaced at each sign-in', async () => {
    let answer = allocationAnswer();
    const { app } = await makeApp(new FakeServer(() => answer));
    expect(await login(app, input, true)).toMatchObject({ kind: 'proceed', allottedParamsAvailable: false });
    answer = loginAnswer();
    expect(await login(app, input, true)).toMatchObject({ kind: 'proceed', allottedParamsAvailable: true });
    expect(app.details!.allottedParameters).toHaveLength(2);
  });

  it('answers the update dialog, the server message, or the legacy default', async () => {
    const server = new FakeServer(() => ({ status: '2' }));
    const { app } = await makeApp(server);
    expect(await login(app, input, true)).toEqual({ kind: 'update' });
    server.responder = () => ({ status: '0', errorMessage: 'Handholding Consultant not yet allocated for the ZEDID: X' });
    expect(await login(app, input, true)).toEqual({ kind: 'toast', message: 'Handholding Consultant not yet allocated for the ZEDID: X' });
    server.responder = () => ({ status: '0' });
    expect(await login(app, input, true)).toEqual({ kind: 'toast', message: 'Invalid Username or Password' });
  });
});

describe('Attendance (several punch pairs a day, 03b / 03d)', () => {
  it('punch rules, today checks, pairs and the day totals', () => {
    const data = { attendanceList: [] as ReturnType<typeof newAttendance>[] };
    const yesterday = new Date(Date.now() - 86_400_000);
    yesterday.setHours(9, 0, 0, 0);
    // Yesterday's pair was never closed: it stays open on its day and does not block today.
    expect(addEntry(data, newAttendance(null, null, 'LOGIN', yesterday))).toBeNull();
    expect(isLoggedInToday(data)).toBe(false);
    expect(nextPunch(data)).toBe('LOGIN');
    expect(addEntry(data, newAttendance(null, null, 'LOGOUT', new Date()))).toBe("You haven't punched in since last punch out");
    const at = (h: number, m: number) => {
      const d = new Date();
      d.setHours(h, m, 0, 0);
      return d;
    };
    expect(addEntry(data, newAttendance(null, 'Visit', 'LOGIN', at(0, 30)))).toBeNull();
    expect(addEntry(data, newAttendance(null, null, 'LOGIN', at(0, 31)))).toBe("You haven't punched out since last punch in");
    expect(isLoggedInToday(data)).toBe(true);
    expect(isAttendanceDoneToday(data)).toBe(false);
    expect(nextPunch(data)).toBe('LOGOUT');
    expect(addEntry(data, newAttendance(null, null, 'LOGOUT', at(3, 30)))).toBeNull();
    expect(isLoggedOutToday(data)).toBe(true);
    expect(isAttendanceDoneToday(data)).toBe(true);
    // A second pair the same day.
    expect(addEntry(data, newAttendance(null, null, 'LOGIN', at(3, 45)))).toBeNull();
    expect(isAttendanceDoneToday(data)).toBe(false);
    expect(isLoggedOutToday(data)).toBe(false);
    expect(openPairToday(data)?.inAt).toBe(at(3, 45).getTime());
    expect(addEntry(data, newAttendance(null, null, 'LOGOUT', at(5, 23)))).toBeNull();
    const pairs = todayPairs(data);
    expect(pairs).toHaveLength(2);
    expect(pairs.map(p => formatMinutes(pairMinutes(p)))).toEqual(['3h 0m', '1h 38m']);
    // A third, still open.
    expect(addEntry(data, newAttendance(null, null, 'LOGIN', at(5, 40)))).toBeNull();
    const days = attendanceDays(data.attendanceList);
    expect(days).toHaveLength(2);
    expect(days[0]!.ongoing).toBe(true);
    expect(days[0]!.minutes).toBe(0);
    expect(days[1]!.pairs).toHaveLength(3);
    expect(days[1]!.minutes).toBe(278);
    expect(formatMinutes(days[1]!.minutes)).toBe('4h 38m');
    expect(days[1]!.ongoing).toBe(true);
    expect(days[1]!.firstIn).toBe(at(0, 30).getTime());
    expect(days[1]!.lastOut).toBe(at(5, 23).getTime());
    expect(data.attendanceList[1]!.comments).toBe('Visit');
  });
});
