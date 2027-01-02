import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { signal } from '@angular/core';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { IdleSession } from './idle-session';

describe('IdleSession (rule 104: 30 minutes without work)', () => {
  const MIN = 60_000;
  const user = signal<{ roleId: number } | null>(null);
  const auth = { currentUser: user, keepAlive: vi.fn(async () => undefined), logout: vi.fn(async () => user.set(null)) };
  let navigate: ReturnType<typeof vi.fn>;
  const key = () => window.dispatchEvent(new Event('keydown'));

  beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    auth.logout.mockClear();
    auth.keepAlive.mockClear();
    user.set(null);
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: AuthService, useValue: auth }] });
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'url', 'get').mockReturnValue('/staff/registered-msme');
    navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true) as never;
    TestBed.inject(IdleSession).start(window);
    user.set({ roleId: 10 });
    TestBed.tick();
  });
  afterEach(() => {
    user.set(null);
    vi.useRealTimers();
  });

  it('signs out after 30 minutes without work, with the way back', async () => {
    await vi.advanceTimersByTimeAsync(29 * MIN);
    expect(auth.logout).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(2 * MIN);
    expect(auth.logout).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { expired: 1, returnUrl: '/staff/registered-msme' } });
  });

  it('keeps somebody signed in who types for hours without saving, and tells the server', async () => {
    for (let i = 0; i < 30; i++) {
      await vi.advanceTimersByTimeAsync(10 * MIN);
      key();
    }
    expect(auth.logout).not.toHaveBeenCalled();
    expect(auth.keepAlive.mock.calls.length).toBeGreaterThan(20);
  });

  it('does not tell the server when nobody works', async () => {
    await vi.advanceTimersByTimeAsync(25 * MIN);
    expect(auth.keepAlive).not.toHaveBeenCalled();
  });

  it('counts the work in another tab of the portal', async () => {
    await vi.advanceTimersByTimeAsync(25 * MIN);
    localStorage.setItem(Object.keys(localStorage).find((k) => k.startsWith('zed.lastWork:'))!, String(Date.now()));
    await vi.advanceTimersByTimeAsync(20 * MIN);
    expect(auth.logout).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(11 * MIN);
    expect(auth.logout).toHaveBeenCalledTimes(1);
  });

  it('ends the sign-in at the first touch after the computer slept', async () => {
    vi.setSystemTime(Date.now() + 45 * MIN);
    key();
    await vi.advanceTimersByTimeAsync(0);
    expect(auth.logout).toHaveBeenCalledTimes(1);
  });
});
