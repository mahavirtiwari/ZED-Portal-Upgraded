import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';

export type DashCellKind = 'tick' | 'choice' | 'multi' | 'always' | 'none';

/** One dashboard of a user type (Users/DashboardTypeAccess on the server). */
export interface DashCell {
  dashboard: string;
  kind: DashCellKind;
  options: string[];
  what: string | null;
  on: boolean;
  chosen: string[];
}

export interface DashRow {
  type: string;
  group: 'admin' | 'people';
  module: string;
  organisation: boolean;
  cells: DashCell[];
}

interface AccessResponse {
  portal: string;
  dashboards: string[];
  rows: DashRow[];
}

export const DASHBOARD_ACCESS_API = '/api/staff/accounts/dashboard-access';

/**
 * 2026-12-12 (approved design docs/design/dashboard-access-2026-12-12.html): Admin → User Management → "Dashboards" (side panel): per
 * user type of the chosen portal, which dashboards (TAT, Financial, MIS, and on ZED Certification Incentives) its logins open and what
 * they see. The admin logins see their states; an agency its whole team's or its own cases and its payouts; an assessor its own cases.
 * A tick's box is greyed until the tick is on. The dashboard ticks left the login forms; a login sees the change at its next sign-in.
 */
@Component({
  selector: 'zed-dashboard-access',
  imports: [SideDrawer, TextPipe],
  template: `
    <zed-side-drawer id="dashboard-access" [wide]="true" [title]="'Dashboards' | t: 'staff.userManagement.dashboardAccess.title'"
                     [subtitle]="'Who opens which dashboard, and what it shows them, by user type' | t: 'staff.userManagement.dashboardAccess.sub'" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (saved()) { <div class="alert alert-success" role="status">{{ 'Saved. Logins see the change in their menu when they sign in next.' | t: 'staff.userManagement.dashboardAccess.saved' }}</div> }
      <p class="dx-note">{{ 'For every login of the type on this portal. The Admin always has every dashboard.' | t: 'staff.userManagement.dashboardAccess.note' }}</p>
      @if (portal() !== 'main') {
        <p class="dx-note" data-main-note>{{ 'Ministry, MSME DFO and Dashboard Admin logins work on ZED Certification: set their dashboards on its panel, for every module.' | t: 'staff.userManagement.dashboardAccess.mainNote' }}</p>
      }
      <div class="table-responsive">
        <table class="table table-zed dx-table">
          <thead>
            <tr>
              <th>{{ 'User type' | t: 'staff.userManagement.dashboardAccess.colType' }}</th>
              @for (d of dashboards(); track d) { <th class="text-center">{{ dashName(d) }}<small>{{ dashSub(d) }}</small></th> }
            </tr>
          </thead>
          <tbody>
            @for (g of groups(); track g.key) {
              <tr class="dx-group"><td [attr.colspan]="dashboards().length + 1">{{ g.label }}</td></tr>
              @for (r of g.rows; track r.type) {
                <tr [attr.data-type]="r.type">
                  <td class="dx-who"><b>{{ typeLabel(r.type) }}</b><small>{{ rowSub(r) }}</small></td>
                  @for (c of r.cells; track c.dashboard) {
                    <td [attr.data-cell]="r.type + ':' + c.dashboard">
                      @switch (c.kind) {
                        @case ('none') { <span class="dx-na">{{ 'Not for this type' | t: 'staff.userManagement.dashboardAccess.none' }}</span> }
                        @case ('always') {
                          <span class="dx-cell"><input type="checkbox" class="form-check-input" checked disabled [attr.aria-label]="dashName(c.dashboard) + ': ' + typeLabel(r.type)" />
                            <small>{{ 'Always (its home page)' | t: 'staff.userManagement.dashboardAccess.always' }}</small></span>
                        }
                        @default {
                          <span class="dx-cell">
                            <input type="checkbox" class="form-check-input" [checked]="c.on" (change)="toggle(r, c)" [attr.aria-label]="dashName(c.dashboard) + ': ' + typeLabel(r.type)" />
                            @if (c.kind === 'choice') {
                              <select class="form-select" [disabled]="!c.on" [value]="c.chosen[0]" (change)="choose(r, c, $any($event.target).value)"
                                      [attr.aria-label]="dashName(c.dashboard) + ': ' + typeLabel(r.type)">
                                @for (o of c.options; track o) { <option [value]="o" [selected]="c.chosen[0] === o">{{ optionLabel(o) }}</option> }
                              </select>
                            } @else if (c.kind === 'multi') {
                              <span class="dx-chips">
                                @for (o of c.options; track o) {
                                  <label [class.off]="!c.on"><input type="checkbox" class="form-check-input" [disabled]="!c.on" [checked]="c.chosen.includes(o)" (change)="pick(r, c, o)" />{{ optionLabel(o) }}</label>
                                }
                              </span>
                            } @else {
                              <small [class.off]="!c.on">{{ whatLabel(r.type.endsWith('MasterAdmin') && c.what === 'states' ? 'own-agencies' : c.what) }}</small>
                            }
                          </span>
                        }
                      }
                    </td>
                  }
                </tr>
              }
            } @empty {
              <tr><td [attr.colspan]="dashboards().length + 1" class="no-data">{{ 'Loading…' | t: 'staff.userManagement.dashboardAccess.loading' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <p class="dx-legend" data-all-note>{{ '"Show all" lets the login tick it on its dashboards; until then a Master Admin sees the agencies it created, and an agency sees its own and its team\\'s steps. Assessors, consultants and officers always see only their own steps.' | t: 'staff.userManagement.dashboardAccess.allNote' }}</p>
      <p class="dx-legend">{{ 'TAT shows the delays of the cases within the reach of the login. Financial is read only: the tabs given, or the own payouts of an agency. MIS is view only unless "View and edit targets" is chosen. Unit names are shown in full on every dashboard.' | t: 'staff.userManagement.dashboardAccess.legend' }}</p>
      <div drawer-foot class="dx-foot">
        <button type="button" class="btn btn-secondary" (click)="closed.emit()">{{ 'Close' | t: 'staff.userManagement.dashboardAccess.close' }}</button>
        <button type="button" class="btn btn-primary" [disabled]="busy() || !rows().length" (click)="save()" data-save>{{ 'Save' | t: 'staff.userManagement.dashboardAccess.save' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .dx-note, .dx-legend { font-size: 13px; color: #3d5559; }
    .dx-table th small { display: block; margin-top: 3px; font-size: 11px; font-weight: 500; text-transform: none; letter-spacing: 0; }
    .dx-table td { vertical-align: top; text-align: center; padding: 10px 8px; }
    .dx-table td.dx-who { text-align: left; }
    .dx-who small { display: block; margin-top: 2px; font-size: 12px; color: #5f6f70; }
    .dx-group td { background: var(--zt-tint); color: var(--zt-ink); font-weight: 700; font-size: 13px; text-align: left; }
    .dx-cell { display: flex; flex-direction: column; align-items: center; gap: 6px; }
    .dx-cell small, .dx-na { font-size: 12px; color: #5f6f70; }
    .dx-cell small.off, .dx-chips label.off { color: #8c9b9c; }
    .dx-cell .form-select { width: auto; max-width: 170px; padding: 2px 26px 2px 8px; font-size: 12px; }
    .dx-chips { display: flex; flex-wrap: wrap; justify-content: center; gap: 4px 10px; max-width: 200px; }
    .dx-chips label { display: flex; align-items: center; gap: 4px; font-size: 12px; }
    .dx-foot { display: flex; justify-content: flex-end; gap: 8px; }
  `,
})
export class DashboardAccessPanel {
  private readonly http = inject(HttpClient);

  readonly closed = output<void>();

  protected readonly rows = signal<DashRow[]>([]);
  protected readonly dashboards = signal<string[]>([]);
  protected readonly portal = signal('main');
  protected readonly error = signal('');
  protected readonly saved = signal(false);
  protected readonly busy = signal(false);

  protected readonly groups = computed(() => {
    const list = this.rows();
    const people = this.portal() === 'consultancy'
      ? t('staff.userManagement.dashboardAccess.groupOrganisations', 'Organisations and their people')
      : t('staff.userManagement.dashboardAccess.groupAgencies', 'Agencies and their people');
    return [
      { key: 'admin', label: t('staff.userManagement.dashboardAccess.groupAdmin', 'Admin logins'), rows: list.filter((r) => r.group === 'admin') },
      { key: 'people', label: people, rows: list.filter((r) => r.group === 'people') },
    ].filter((g) => g.rows.length);
  });

  constructor() {
    void this.load();
  }

  private set(r: AccessResponse): void {
    this.portal.set(r.portal);
    this.dashboards.set(r.dashboards);
    this.rows.set(r.rows);
  }

  private async load(): Promise<void> {
    try {
      this.set(await firstValueFrom(this.http.get<AccessResponse>(DASHBOARD_ACCESS_API)));
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    }
  }

  private update(r: DashRow, c: DashCell, change: Partial<DashCell>): void {
    this.saved.set(false);
    this.rows.update((list) => list.map((x) => (x.type !== r.type ? x
      : { ...x, cells: x.cells.map((y) => (y.dashboard === c.dashboard ? { ...y, ...change } : y)) })));
  }

  /** A multi cell ticked with nothing chosen gets every option; a choice cell keeps its option. */
  protected toggle(r: DashRow, c: DashCell): void {
    const on = !c.on;
    this.update(r, c, { on, chosen: on && c.kind === 'multi' && !c.chosen.length ? [...c.options] : c.chosen });
  }

  protected choose(r: DashRow, c: DashCell, value: string): void {
    this.update(r, c, { chosen: [value] });
  }

  /** Unticking the last option of a multi cell switches the dashboard off. */
  protected pick(r: DashRow, c: DashCell, option: string): void {
    const chosen = c.chosen.includes(option) ? c.chosen.filter((o) => o !== option) : c.options.filter((o) => o === option || c.chosen.includes(o));
    this.update(r, c, { chosen, on: chosen.length > 0 });
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      this.set(await firstValueFrom(this.http.put<AccessResponse>(DASHBOARD_ACCESS_API, {
        types: this.rows().map((r) => ({ type: r.type, cells: r.cells.map((c) => ({ dashboard: c.dashboard, on: c.on, chosen: c.chosen })) })),
      })));
      this.saved.set(true);
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }

  protected dashName(d: string): string {
    switch (d) {
      case 'tat': return t('staff.userManagement.dashboardAccess.dash.tat', 'TAT');
      case 'financial': return t('staff.userManagement.dashboardAccess.dash.financial', 'Financial');
      case 'mis': return t('staff.userManagement.dashboardAccess.dash.mis', 'MIS');
      case 'incentives': return t('staff.userManagement.dashboardAccess.dash.incentives', 'Incentives');
      case 'all': return t('staff.userManagement.dashboardAccess.dash.all', 'Show all');
      default: return d;
    }
  }

  protected dashSub(d: string): string {
    switch (d) {
      case 'tat': return t('staff.userManagement.dashboardAccess.dashSub.tat', 'Delays of the cases in reach');
      case 'financial': return t('staff.userManagement.dashboardAccess.dashSub.financial', 'Subsidies and payouts');
      case 'mis': return t('staff.userManagement.dashboardAccess.dashSub.mis', 'Targets and progress');
      case 'incentives': return t('staff.userManagement.dashboardAccess.dashSub.incentives', 'Scheme dashboard');
      case 'all': return t('staff.userManagement.dashboardAccess.dashSub.all', 'The tick on its dashboards');
      default: return '';
    }
  }

  protected optionLabel(o: string): string {
    switch (o) {
      case 'team': return t('staff.userManagement.dashboardAccess.option.team', 'Whole team');
      case 'own': return t('staff.userManagement.dashboardAccess.option.own', 'Own cases');
      case 'view': return t('staff.userManagement.dashboardAccess.option.view', 'View only');
      case 'edit': return t('staff.userManagement.dashboardAccess.option.edit', 'View and edit targets');
      case 'certification': return t('staff.userManagement.dashboardAccess.tab.certification', 'Certification');
      case 'handholding': return t('staff.userManagement.dashboardAccess.tab.handholding', 'Handholding');
      case 'surveillance': return t('staff.userManagement.dashboardAccess.tab.surveillance', 'Surveillance');
      case 'incentives': return t('staff.userManagement.dashboardAccess.tab.incentives', 'Incentives');
      default: return o;
    }
  }

  protected whatLabel(w: string | null): string {
    switch (w) {
      case 'states': return t('staff.userManagement.dashboardAccess.what.states', 'Its states');
      case 'all-india': return t('staff.userManagement.dashboardAccess.what.allIndia', 'All India');
      case 'own-state': return t('staff.userManagement.dashboardAccess.what.ownState', 'Its state');
      case 'payouts': return t('staff.userManagement.dashboardAccess.what.payouts', 'Its own payouts');
      case 'certification': return t('staff.userManagement.dashboardAccess.what.certification', 'Certification tab');
      case 'handholding': return t('staff.userManagement.dashboardAccess.what.handholding', 'Handholding tab');
      case 'surveillance': return t('staff.userManagement.dashboardAccess.what.surveillance', 'Surveillance tab');
      case 'incentives': return t('staff.userManagement.dashboardAccess.what.incentives', 'Incentives tab');
      case 'own': return t('staff.userManagement.dashboardAccess.option.own', 'Own cases');
      case 'view': return t('staff.userManagement.dashboardAccess.option.view', 'View only');
      case 'own-agencies': return this.portal() === 'consultancy' ? t('staff.userManagement.dashboardAccess.what.ownOrgs', 'The organisations it created')
        : t('staff.userManagement.dashboardAccess.what.ownAgencies', 'The agencies it created');
      case 'all-agencies': return this.portal() === 'consultancy' ? t('staff.userManagement.dashboardAccess.what.allOrgs', 'Every organisation in its sector, states and levels')
        : t('staff.userManagement.dashboardAccess.what.allAgencies', 'Every agency in its sector, states and levels');
      case 'all-steps': return t('staff.userManagement.dashboardAccess.what.allSteps', "Every step of its own cases, the unit's and the Operation Admin's too");
      default: return w ?? '';
    }
  }

  protected rowSub(r: DashRow): string {
    const module = r.module === 'all' ? t('staff.userManagement.dashboardAccess.module.all', 'Every module')
      : r.module === 'Certification' ? t('staff.userManagement.dashboardAccess.module.certification', 'Certification')
      : r.module === 'Handholding' ? t('staff.userManagement.dashboardAccess.module.handholding', 'Handholding')
      : r.module === 'Surveillance' ? t('staff.userManagement.dashboardAccess.module.surveillance', 'Surveillance')
      : t('staff.userManagement.dashboardAccess.module.incentives', 'Incentives');
    const reach = r.group === 'people'
      ? (r.organisation ? t('staff.userManagement.dashboardAccess.reach.team', 'itself and its team') : t('staff.userManagement.dashboardAccess.reach.self', 'only itself'))
      : r.type === 'Ministry' ? t('staff.userManagement.dashboardAccess.reach.allIndia', 'All India')
      : r.type === 'Dfo' ? t('staff.userManagement.dashboardAccess.reach.ownState', 'each its own state')
      : t('staff.userManagement.dashboardAccess.reach.states', 'its states');
    return `${module} · ${reach}`;
  }

  /** The type's name on the chosen portal (the Surveillance portal's agencies and assessors are its surveillance ones). */
  protected typeLabel(type: string): string {
    const surveillance = this.portal() === 'surveillance';
    switch (type) {
      case 'MasterAdmin': return t('staff.userManagement.dashboardAccess.type.masterAdmin', 'Master Admin');
      case 'IncentivesMasterAdmin': return t('staff.userManagement.dashboardAccess.type.incentivesMasterAdmin', 'Incentives Master Admin');
      case 'Ministry': return t('staff.userManagement.dashboardAccess.type.ministry', 'Ministry');
      case 'Dfo': return t('staff.userManagement.dashboardAccess.type.dfo', 'MSME DFO');
      case 'DashboardAdmin': return t('staff.userManagement.dashboardAccess.type.dashboardAdmin', 'Dashboard Admin');
      case 'AssessmentAgency': return surveillance ? t('staff.userManagement.feedbackAccess.type.surveillanceAgency', 'Surveillance agencies')
        : t('staff.userManagement.feedbackAccess.type.assessmentAgency', 'Assessment agencies');
      case 'Assessor': return surveillance ? t('staff.userManagement.feedbackAccess.type.surveillanceAssessor', 'Surveillance assessors')
        : t('staff.userManagement.feedbackAccess.type.assessor', 'Assessors');
      case 'ConsultantOrganisation': return t('staff.userManagement.feedbackAccess.type.consultantOrganisation', 'Consultant organisations');
      case 'Consultant': return t('staff.userManagement.feedbackAccess.type.consultant', 'Consultants');
      case 'IncentiveAgency': return t('staff.userManagement.feedbackAccess.type.incentiveAgency', 'Incentive agencies');
      case 'VerificationOfficer': return t('staff.userManagement.feedbackAccess.type.verificationOfficer', 'Verification officers');
      default: return type;
    }
  }
}
