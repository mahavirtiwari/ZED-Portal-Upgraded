import { CLOCK_LIMIT_MS, noteServerTime, phoneClockProblem } from '../src/device/phoneClock';
import { findCurrentLocation, LOCATION_KEPT_MS, recentLocation } from '../src/location/location';
import { setZedDeviceForTesting } from '../src/native';

const NOW = Date.UTC(2026, 11, 30, 10, 30);
let clock: { autoTime: boolean; utcOffsetMinutes: number; now: number; serverTime: number };
let noted: number[];
let location: () => Promise<unknown>;

beforeEach(() => {
  clock = { autoTime: true, utcOffsetMinutes: 330, now: NOW, serverTime: NOW };
  noted = [];
  location = async () => ({ latitude: 28.6, longitude: 77.2, latitudeText: '28.6', longitudeText: '77.2', accuracy: 5, time: NOW });
  setZedDeviceForTesting({
    getClock: () => clock,
    noteServerTime: (ms: number) => noted.push(ms),
    isGpsEnabled: () => true,
    getCurrentLocation: () => location(),
  } as never);
});
afterEach(() => {
  setZedDeviceForTesting(null);
  jest.restoreAllMocks();
});

describe('the time printed on a picture (2026-12-30)', () => {
  it('takes pictures only on automatic, Indian and correct time', () => {
    expect(phoneClockProblem()).toBeNull();
    clock = { ...clock, autoTime: false };
    expect(phoneClockProblem()).toBe('auto');
    // The reported visit: another time zone moves 4 PM to 7 PM with the automatic time still on.
    clock = { ...clock, autoTime: true, utcOffsetMinutes: 510 };
    expect(phoneClockProblem()).toBe('zone');
  });

  it('knows a changed clock without internet, ahead or behind, from the last answer of the server', () => {
    clock = { ...clock, serverTime: NOW - 3 * 3600_000 };
    expect(phoneClockProblem()).toBe('wrong');
    clock = { ...clock, serverTime: NOW + 3 * 3600_000 };
    expect(phoneClockProblem()).toBe('wrong');
    clock = { ...clock, serverTime: NOW + CLOCK_LIMIT_MS };
    expect(phoneClockProblem()).toBeNull();
    clock = { ...clock, serverTime: 0 }; // no answer since the phone was switched on
    expect(phoneClockProblem()).toBeNull();
  });

  it("reads the server's time from an answer's Date header only when it is one", () => {
    noteServerTime('Wed, 30 Dec 2026 10:30:00 GMT');
    noteServerTime(null);
    noteServerTime('yesterday');
    expect(noted).toEqual([NOW]);
  });
});

describe('the place of a picture (2026-12-30)', () => {
  it('refuses a mocked location and a clock that is not the satellites’ time, with a reason', async () => {
    location = async () => Promise.reject(Object.assign(new Error('mocked'), { code: 'MOCKED' }));
    expect(await findCurrentLocation()).toEqual({ kind: 'connection-failure', message: 'mocked' });
    location = async () => Promise.reject(Object.assign(new Error('x'), { code: 'CLOCK' }));
    expect(await findCurrentLocation()).toEqual({ kind: 'connection-failure', message: expect.stringContaining("phone's time is not correct") });
  });

  it('uses a found location for five minutes, then finds it again', async () => {
    const at = jest.spyOn(Date, 'now').mockReturnValue(NOW);
    const found = await findCurrentLocation();
    const coords = found.kind === 'ok' ? found.coords : null;
    expect(coords).toEqual({ latitude: '28.6', longitude: '77.2' });
    expect(recentLocation(coords)).toBe(coords);
    at.mockReturnValue(NOW + LOCATION_KEPT_MS);
    expect(recentLocation(coords)).toBeNull();
    expect(recentLocation({ latitude: '28.6', longitude: '77.2' })).toBeNull(); // not found by the phone now
  });
});
