import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { AuthService, MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { PORTAL_SYSTEM } from '../../portal-system';
import { AdminPortalService } from '../admin-portal';
import { StaffRole } from '../staff-menu';
import { ToastService } from '../toast';
import { TextPipe } from '../../content/page-text';

export const TEST_RECORD_API = '/api/staff/data-health/test-record';

export type TestRecordKind = 'user' | 'po';

/**
 * 2026-12-05 (after the Master Admin audit): the Admin's "Is test record" tick of a login or a purchase order (migration 0140: the
 * IsTestRecord column of dbo.Users / dbo.PurchaseOrders). A ticked record stays on the lists but is left out of the automatic
 * allotment, the dashboards and the MIS counts. Shown only to the Admin on the main portal (the API is main's, Admin only); the
 * current value is read when no <code>value</code> is given. Used on User Management's edit form, the PO card and Data health.
 */
@Component({
  selector: 'zed-test-record-tick',
  imports: [TextPipe],
  template: `
    @if (shown() && target()) {
      <label class="trt" [class.on]="isTest()" [class.compact]="compact()">
        <input type="checkbox" class="form-check-input" [checked]="isTest()" [disabled]="busy() || !ready()" (change)="toggle($any($event.target))"
               [attr.data-test-record]="kind() + ':' + id()" />
        <span class="trt-text">
          <b>{{ 'Is test record' | t: 'staff.testRecord.label' }}</b>
          @if (!compact()) { <small>{{ 'Left out of the automatic allotment, the dashboards and the MIS counts.' | t: 'staff.testRecord.help' }}</small> }
        </span>
      </label>
    }
  `,
  styles: `
    :host { display: block; }
    .trt { display: inline-flex; align-items: flex-start; gap: 8px; margin: 0; padding: 8px 12px; border: 1px solid #dde7e8; border-radius: 10px; background: #fff;
      cursor: pointer; max-width: 100%; }
    .trt.on { border-color: #e2a23b; background: #fff8ec; }
    .trt.compact { padding: 4px 8px; border-radius: 8px; }
    .trt input { margin-top: 2px; flex: none; }
    .trt-text b { display: block; font-size: 13px; font-weight: 600; color: var(--zt-ink); }
    .trt-text small { display: block; font-size: 12px; color: #5f6f70; overflow-wrap: anywhere; }
  `,
})
export class TestRecordTick {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);

  readonly kind = input.required<TestRecordKind>();
  readonly id = input.required<string | number>();
  /** The value when the caller already has it (a list); otherwise it is read. */
  readonly value = input<boolean | null>(null);
  readonly compact = input(false);
  /** On a screen with the portal switch (User Management): the switch's portal (main or Consultancy; none on Surveillance). */
  readonly followPortal = input(false);
  /** 2026-12-13 (Admin audit follow-up): whose record it is — main's or the Consultancy portal's (ZED_CONSULTANT, written from main). */
  readonly portal = input<'main' | 'consultancy'>('main');
  protected readonly portals = inject(AdminPortalService);
  /** The portal whose record is ticked, or null where there is no tick (Surveillance's logins follow main's). */
  protected readonly target = computed(() => {
    const p = this.followPortal() ? this.portals.current() : this.portal();
    return p === 'main' || p === 'consultancy' ? p : null;
  });
  /** The new value after a save. */
  readonly changed = output<boolean>();

  protected readonly shown = signal(PORTAL_SYSTEM === 'main' && inject(AuthService).currentUser()?.roleId === StaffRole.Admin);
  protected readonly isTest = signal(false);
  protected readonly ready = signal(false);
  protected readonly busy = signal(false);

  constructor() {
    effect(() => {
      const kind = this.kind();
      const id = String(this.id() ?? '');
      const given = this.value();
      const portal = this.target();
      untracked(() => {
        if (!this.shown() || !id || !portal) return;
        if (given !== null) {
          this.isTest.set(given);
          this.ready.set(true);
        } else {
          void this.load(kind, id, portal);
        }
      });
    });
  }

  private async load(kind: TestRecordKind, id: string, portal: string): Promise<void> {
    this.ready.set(false);
    try {
      const r = await firstValueFrom(this.http.get<{ found: boolean; isTest: boolean }>(TEST_RECORD_API, { params: { kind, id, portal } }));
      this.isTest.set(r.isTest);
      this.ready.set(r.found);
    } catch {
      this.ready.set(false);
    }
  }

  protected async toggle(box: HTMLInputElement): Promise<void> {
    const isTest = box.checked;
    this.busy.set(true);
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(TEST_RECORD_API, { kind: this.kind(), id: String(this.id()), isTest, portal: this.target() }));
      this.isTest.set(isTest);
      this.changed.emit(isTest);
      this.toast.success(r.message);
    } catch (err) {
      box.checked = !isTest;   // not saved: the box shows the stored value again
      this.toast.error(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
