import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '@zed/shared';
import { PORTAL_SYSTEM } from '../../portal-system';
import { firstValueFrom } from 'rxjs';
import { StaffRole, isIncentivesAdmin } from '../staff-menu';
import { TextPipe } from '../../content/page-text';
import { PersonLink } from '../linkage/person-link';

/** Per agency (AgencyAcceptance.AgencyStats). */
export interface AgencyAcceptanceStats { agencyId: string; agencyName: string | null; lapsed: number; waiting: number; overdue: number }

/**
 * 2026-12-04 (agency acceptance window): the staff dashboard's "Agency acceptance" card for the Master Admin (main, Surveillance):
 * per agency the units it let lapse (all time; kept on Users.AcceptanceLapses for a later rating), and those waiting for it now and
 * overdue; a link to Monitoring's list. Shown only when an agency has any. Not part of an export.
 */
@Component({
  selector: 'zed-agency-acceptance-card',
  imports: [PersonLink, RouterLink, TextPipe],
  template: `
    @if (rows().length) {
      <section class="aa no-export" aria-labelledby="aa-h" data-agency-acceptance>
        <div class="aa-head">
          <h2 class="aa-h" id="aa-h">{{ 'Agency acceptance' | t: 'staff.dashboard.acceptance.heading' }}</h2>
          <a routerLink="/staff/monitoring" [queryParams]="{ acceptance: 1 }">{{ 'Units waiting for agency acceptance →' | t: 'staff.dashboard.acceptance.link' }}</a>
        </div>
        <div class="table-responsive">
          <table class="table table-zed aa-table">
            <thead>
              <tr>
                <th>{{ 'Agency' | t: 'staff.dashboard.acceptance.column.agency' }}</th>
                <th class="text-end">{{ 'Not accepted in time (all time)' | t: 'staff.dashboard.acceptance.column.lapsed' }}</th>
                <th class="text-end">{{ 'Waiting now' | t: 'staff.dashboard.acceptance.column.waiting' }}</th>
                <th class="text-end">{{ 'Overdue now' | t: 'staff.dashboard.acceptance.column.overdue' }}</th>
              </tr>
            </thead>
            <tbody>
              @for (r of rows(); track r.agencyId) {
                <tr [attr.data-agency]="r.agencyId">
                  <td><zed-person-link [id]="r.agencyId" [name]="r.agencyName" /><small class="aa-sub">{{ r.agencyId }}</small></td>
                  <td class="text-end" [class.aa-bad]="r.lapsed > 0">{{ r.lapsed }}</td>
                  <td class="text-end">{{ r.waiting }}</td>
                  <td class="text-end" [class.aa-bad]="r.overdue > 0">{{ r.overdue }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    }
  `,
  styles: `
    .aa { margin: 0 0 18px; padding: 14px 16px; border-radius: 12px; background: #fff; box-shadow: 0 1px 3px rgba(16, 61, 64, 0.12); }
    .aa-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px; margin-bottom: 10px; }
    .aa-h { margin: 0; font-size: 16px; font-weight: 700; color: #17373b; }
    .aa-head a { font-size: 13px; font-weight: 600; }
    .aa-table { margin-bottom: 0; font-size: 13px; }
    .aa-table td { vertical-align: middle; overflow-wrap: anywhere; }
    .aa-sub { display: block; color: #6f8487; font-size: 11.5px; }
    .aa-bad { color: #b42318; font-weight: 700; }
  `,
})
export class AgencyAcceptanceCard {
  private readonly http = inject(HttpClient);
  protected readonly rows = signal<AgencyAcceptanceStats[]>([]);

  constructor() {
    const user = inject(AuthService).currentUser();
    if (PORTAL_SYSTEM !== 'consultancy' && user?.roleId === StaffRole.MasterAdmin && !isIncentivesAdmin(user)) void this.load();
  }

  private async load(): Promise<void> {
    try {
      const rows = await firstValueFrom(this.http.get<AgencyAcceptanceStats[]>('/api/staff/monitoring/agency-acceptance/agencies'));
      this.rows.set(rows.slice(0, 10));
    } catch {
      this.rows.set([]);
    }
  }
}
