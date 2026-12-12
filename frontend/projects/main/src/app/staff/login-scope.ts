import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { AuthService } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { StaffRole } from './staff-menu';

/** The login's own scope (Users/LoginScopeController): LGD state codes, level codes, sector; empty lists = no limit. */
export interface LoginScopeView {
  states: string[];
  levels: string[];
  sector: string | null;
}

export const LOGIN_SCOPE_API = '/api/staff/login-scope';

/** The roles that can be limited to states / levels (LoginScopes.CanHaveScope); a sub-user (an Operation Admin, ...) too. */
const SCOPED_ROLES: readonly number[] = [StaffRole.StateCoordinator, StaffRole.MasterAdmin, StaffRole.Ministry, StaffRole.SuperAdmin];

/**
 * 2026-12-12 (the user: "everywhere you have to check the filters are corresponding to their corresponding section"): the filter
 * bars offer a scoped login (Dashboard Admin, Master Admin, Ministry, MSME DFO, a sub-user) only its own states and levels. Read once
 * per sign-in; until it answers (and for every other login) nothing is narrowed.
 */
@Injectable({ providedIn: 'root' })
export class LoginScopeService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly view = signal<LoginScopeView | null>(null);
  private readFor = '';

  /** The scope's LGD state codes, upper case (empty: every state). */
  readonly states = computed(() => (this.read()?.states ?? []).filter((s) => s !== '-').map((s) => s.trim().toUpperCase()));
  /** Whether the scope names states (a scope of no state at all lists none). */
  readonly limitsStates = computed(() => (this.read()?.states.length ?? 0) > 0);
  /** The scope's level codes, lower case (empty: every level). */
  readonly levels = computed(() => (this.read()?.levels ?? []).map((l) => l.trim().toLowerCase()));

  /** A state (LGD code) the login's lists can hold. */
  allowsState(code: string | null | undefined): boolean {
    return !this.limitsStates() || this.states().includes((code ?? '').trim().toUpperCase());
  }

  /** A level the login's lists can hold ("" / any level when not limited). */
  allowsLevel(code: string | null | undefined): boolean {
    const levels = this.levels();
    return !levels.length || levels.includes((code ?? '').trim().toLowerCase());
  }

  private read(): LoginScopeView | null {
    return this.view();
  }

  constructor() {
    // Read again when another login signs in (or a sub-user starts acting).
    effect(() => {
      const user = this.auth.currentUser();
      const key = user && (SCOPED_ROLES.includes(user.roleId) || !!user.actingUserId) ? `${user.userId}|${user.actingUserId ?? ''}` : '';
      untracked(() => {
        if (key === this.readFor) return;
        this.readFor = key;
        void this.load(key);
      });
    });
  }

  private async load(key: string): Promise<void> {
    if (!key) {
      this.view.set(null);
      return;
    }
    try {
      const v = await firstValueFrom(this.http.get<LoginScopeView>(LOGIN_SCOPE_API));
      // Only lists of text count (an unexpected answer narrows nothing).
      const list = (x: unknown): string[] => (Array.isArray(x) ? x.filter((i): i is string => typeof i === 'string') : []);
      if (this.readFor === key) this.view.set(v ? { states: list(v.states), levels: list(v.levels), sector: typeof v.sector === 'string' ? v.sector : null } : null);
    } catch {
      if (this.readFor === key) this.view.set(null);
    }
  }
}

/** A state list of LGD codes narrowed to the login's scope. */
export function scopedStates<T>(list: readonly T[], code: (x: T) => string, scope: LoginScopeService): T[] {
  return list.filter((x) => scope.allowsState(code(x)));
}

/** A level list narrowed to the login's scope. */
export function scopedLevels<T>(list: readonly T[], code: (x: T) => string, scope: LoginScopeService): T[] {
  return list.filter((x) => scope.allowsLevel(code(x)));
}
