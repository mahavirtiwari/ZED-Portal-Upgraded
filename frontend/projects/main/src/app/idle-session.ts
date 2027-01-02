import { Injectable, NgZone, effect, inject, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '@zed/shared';
import { apiBasePath } from './api-base';
import { toLoginPage } from './session-expiry';

/** 2027-01-02 (the user on rule 104: "keep the idle time 30 minutes throughout the module"): the server's SessionRevocations.IdleLifetime. */
export const IDLE_MINUTES = 30;
/** How often a page that is worked on without saving (a long form) tells the server, so that the sign-in does not end meanwhile. */
const TELL_SERVER_MINUTES = 5;
const MINUTE = 60_000;
const SIGNS_OF_WORK = ['pointerdown', 'pointermove', 'keydown', 'input', 'wheel', 'scroll', 'touchstart'];

/**
 * Signs out after {@link IDLE_MINUTES} without any work on the page, and never while somebody works: typing, clicking and scrolling count,
 * also when nothing is saved. A page's own refreshing (the remote assessment, the edit guard) does not count. Every tab of this portal shares the time
 * of the last work (localStorage), so a forgotten second tab does not end the one that is worked in.
 */
@Injectable({ providedIn: 'root' })
export class IdleSession {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly zone = inject(NgZone);
  private readonly key = 'zed.lastWork:' + apiBasePath();
  private last = Date.now();
  private stored = 0;
  private told = Date.now();
  private ending = false;

  constructor() {
    // Signed in, or the page opened: the time starts.
    effect(() => {
      if (this.auth.currentUser()) untracked(() => { this.told = Date.now(); this.keep(Date.now()); });
    });
  }

  start(win: Window): void {
    this.zone.runOutsideAngular(() => {
      for (const sign of SIGNS_OF_WORK) win.addEventListener(sign, () => this.worked(), { capture: true, passive: true });
      win.document.addEventListener('visibilitychange', () => this.check());
      win.setInterval(() => this.check(), MINUTE / 2);
    });
  }

  /** The first touch after the computer slept comes too late: the time was over. */
  private worked(): void {
    if (!this.auth.currentUser()) return;
    const now = Date.now();
    if (now - this.last >= IDLE_MINUTES * MINUTE && this.check()) return;
    this.last = now;
    if (now - this.stored >= 5_000) this.keep(now);
  }

  private keep(now: number): void {
    this.last = this.stored = now;
    try {
      localStorage.setItem(this.key, String(now));
    } catch {
      // Storage blocked: this tab keeps its own time.
    }
  }

  /** True when the sign-in was ended. */
  private check(): boolean {
    if (!this.auth.currentUser() || this.ending) return this.ending;
    try {
      this.last = Math.max(this.last, Number(localStorage.getItem(this.key)) || 0);
    } catch {
      // As above.
    }
    const now = Date.now();
    if (now - this.last >= IDLE_MINUTES * MINUTE) {
      this.zone.run(() => void this.end());
      return true;
    }
    if (this.last > this.told && now - this.told >= TELL_SERVER_MINUTES * MINUTE) {
      this.told = now;
      void this.auth.keepAlive();
    }
    return false;
  }

  private async end(): Promise<void> {
    this.ending = true;
    const user = this.auth.currentUser();
    try {
      await this.auth.logout();
      if (user && /^\/(staff|msme)\b/.test(this.router.url)) toLoginPage(this.router, user.roleId);
    } finally {
      this.ending = false;
    }
  }
}
